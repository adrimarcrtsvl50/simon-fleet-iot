# Diseño técnico — Simon Fleet

Monitoreo de flotas: recibe telemetría, predice el combustible, avisa en vivo y sigue usable sin conexión.
Las decisiones están aquí. Cómo ejecutarlo está en [SETUP.md](SETUP.md).

Los tres puntos que pide la prueba: [autenticación](#3-autenticación), [alertas predictivas](#4-alertas-predictivas) y [funcionamiento sin conexión](#7-sin-conexión-web).

## 1. Arquitectura

```mermaid
flowchart LR
    SIM[Simulador<br/>5 dispositivos IoT] -- "POST /api/telemetry/batch<br/>X-Device-Key" --> API
    subgraph Backend [.NET 10]
        API[API REST<br/>Minimal API] --> ING[Ingesta]
        ING --> PRED[FuelPredictor<br/>+ política de alertas]
        ING --> DB[(PostgreSQL)]
        PRED --> HUB[Hub WebSocket]
        PRED --> PUSH[Cola de push]
    end
    HUB -- "vehicle / alert" --> WEB[Web · React PWA]
    HUB -- "vehicle / alert" --> MOB[Móvil · Expo]
    PUSH -- Expo Push --> MOB
    WEB <-- "REST + JWT" --> API
    MOB <-- "REST + JWT" --> API
    WEB --- IDB[(IndexedDB)]
    MOB --- LS[(Almacenamiento local)]
```

| Proyecto | Responsabilidad | Dependencias |
|---|---|---|
| `SimonFleet.Core` | JWT, contraseñas, predicción, alertas, máscara de IDs y validación de lecturas | Ninguna: solo la BCL de .NET |
| `SimonFleet.Api` | HTTP, WebSocket, PostgreSQL y notificaciones | Core, EF Core, Npgsql |
| `SimonFleet.Simulator` | Cinco vehículos que envían lecturas por HTTP | Ninguna del servidor |
| `SimonFleet.Tests` | Pruebas unitarias y de integración | xUnit, Testcontainers |

`Core` no referencia paquetes NuGet. El JWT es código propio y la lógica crítica se prueba sin base de datos, sin reloj real y sin red.

## 2. Stack

| Pieza | Elección | Motivo |
|---|---|---|
| Backend | C# / .NET 10, Minimal API | Pedido en la prueba. Criptografía y WebSockets vienen en la plataforma. |
| Base de datos | PostgreSQL 17 | Ingesta sin duplicados (`ON CONFLICT`), series con `date_bin` e índices parciales. |
| Datos | EF Core, y SQL directo en la ingesta y el histórico | EF cubre el modelo y las migraciones. El SQL se usa donde importa el volumen. |
| Tiempo real | WebSocket nativo | Lo pide el enunciado. El cliente es el del navegador y el de React Native. |
| Web | React 19 + Vite | Panel con sesión. Una SPA simplifica el service worker. |
| Datos locales | IndexedDB (Dexie) | Consultas por rango de tiempo y pantallas que se actualizan solas. |
| Mapa | MapLibre + OpenFreeMap | Sin clave de API. |
| Gráficos | Recharts en la web; SVG en el móvil | Dos series temporales. |
| Móvil | Expo (React Native) | Mismo lenguaje y la misma idea de sincronización que la web. |

## 3. Autenticación

`SimonFleet.Core/Auth/JwtService.cs` firma y valida los tokens con `HMACSHA256` y `Base64Url`. No usa librerías de JWT.

```
token = base64url(header) . base64url(payload) . base64url( HMAC-SHA256(secreto, header.payload) )
```

```mermaid
sequenceDiagram
    participant C as Cliente
    participant A as API
    C->>A: POST /api/auth/login {email, password}
    A->>A: PBKDF2 verifica la contraseña
    A-->>C: {accessToken, expiresAt, user}
    C->>A: GET /api/vehicles · Authorization: Bearer <token>
    A->>A: JwtService.Validate
    A-->>C: 200 con la vista de su rol
```

La validación, en este orden:

1. Tres segmentos en base64url y un máximo de 4 KB.
2. `alg` exactamente `HS256`. Así se rechazan `alg: none` y un algoritmo distinto al de la firma.
3. La firma se recalcula y se compara en tiempo constante (`FixedTimeEquals`).
4. Los claims se leen después de comprobar la firma: `exp`, `nbf`, `iss`, `aud` y un `role` conocido, con 30 s de tolerancia de reloj.

Un token inválido no lanza una excepción: `Validate` devuelve el motivo (`Expired`, `InvalidSignature`…). `ManualJwtAuthenticationHandler` es el único puente con ASP.NET Core y usa las políticas normales (`AdminOnly`).

Otras medidas:

- Contraseñas con PBKDF2-HMAC-SHA256, 600 000 iteraciones y salt por usuario. Las iteraciones van en el hash para poder subirlas después.
- El login responde igual, y tarda lo mismo, si el correo no existe.
- Hay un límite de intentos por IP.
- Los vehículos usan `X-Device-Key`. Un JWT no puede enviar lecturas y una clave de dispositivo no puede leer la flota.
- El WebSocket se autentica con el primer mensaje (`{"type":"auth","token":"…"}`), en menos de 5 s. El token no viaja en la URL. Al expirar, la conexión se cierra.
- La API no arranca si el secreto JWT tiene menos de 32 caracteres.
- Si el usuario ya no existe, las lecturas siguen hasta que el token expire. Reconocer una alerta comprueba que siga existiendo y responde 401. El WebSocket hace esa comprobación una vez, al conectar.
- El identificador de los usuarios de demostración sale del correo (SHA-256, UUID versión 8). Al borrar la base vuelven con el mismo id y la sesión abierta sigue siendo válida.

El token dura 60 minutos (8 horas en desarrollo). No hay refresh tokens: al expirar se inicia sesión de nuevo.

## 4. Alertas predictivas

El requisito es avisar cuando queda menos de una hora de autonomía. `FuelPredictor` es una función pura: lecturas entran, una predicción sale.

1. Usa los últimos 30 minutos contados desde la última lectura del vehículo, para que un lote atrasado se evalúe igual.
2. Si el combustible sube más del 5 % del tanque, descarta lo anterior: hubo una recarga.
3. La tasa es la pendiente de mínimos cuadrados sobre tiempo y litros. Usa todas las lecturas de la ventana.
4. Autonomía = combustible actual / tasa de consumo.

| Autonomía | Estado | Efecto |
|---|---|---|
| ≥ 1 h | `normal` | — |
| < 1 h | `warning` | Crea la alerta |
| < 30 min | `critical` | Escala la alerta |
| consumo ≈ 0 | `idle` | Detenido: sin estimación |
| < 3 lecturas o < 5 min | `insufficientData` | Sin estimación |

`LowFuelAlertPolicy` añade dos reglas. Hay como máximo una alerta activa por vehículo (índice único parcial). La alerta nace por debajo de 1 h y solo se cierra por encima de 1,2 h, o al detectar una recarga. Esa banda evita una alerta nueva cada pocos segundos.

Todo ocurre en una transacción. Después de confirmarla se avisa por WebSocket a los administradores y se encola el push.

El modelo supone un consumo lineal en esa ventana. No conoce la ruta ni la carga. Es simple y se puede comprobar con tests.

## 5. Privacidad y roles

| | Administrador | Operador |
|---|---|---|
| ID de dispositivo | `DEV-8F3A-XC54` | `DEV-****-XC54` |
| Posición, velocidad, combustible | Sí | Sí |
| Autonomía y consumo estimados | Sí | No |
| Alertas | Sí | No (403) |

El recorte se hace en el servidor, en `VehicleMapper.ToDto`, tanto en REST como en el WebSocket. El operador no recibe el ID real. Ocultar la pestaña en la interfaz es solo comodidad. Al cerrar sesión se borra la base local.

## 6. Ingesta

- El índice único `(vehicle_id, recorded_at)` y `ON CONFLICT DO NOTHING` permiten reenviar el mismo lote sin duplicados.
- En un lote se guardan las lecturas válidas y se devuelven las inválidas con su motivo.
- `vehicle_states` guarda la última predicción: el panel lee una fila por vehículo.
- El histórico se agrupa con `date_bin` y devuelve como máximo 300 puntos.
- Cada WebSocket tiene una cola con tope. Si se llena, ese cliente pierde mensajes viejos y el resto sigue.
- El push sale en segundo plano. Si Expo no responde, la ingesta continúa.
- El simulador guarda cada lectura hasta que la API la confirma. Si la API cae, acumula y reenvía.

## 7. Sin conexión (web)

La interfaz solo lee IndexedDB. La red se limita a mantener esa base al día. Con o sin red, las pantallas hacen lo mismo.

```mermaid
flowchart LR
    REST[REST] --> SYNC[Sincronización]
    WS[WebSocket] --> SYNC
    SYNC --> IDB[(IndexedDB)]
    IDB -- useLiveQuery --> UI[Interfaz]
    UI -- acción --> OUT[Outbox]
    OUT --> IDB
    OUT -. al reconectar .-> REST
```

| Situación | Qué ocurre |
|---|---|
| Abrir sin red | El service worker tiene HTML, JS, CSS y el worker del mapa |
| Ver datos | Flota, alertas y la última hora de cada vehículo están en IndexedDB |
| Mapa | Las teselas ya vistas quedan 7 días en caché |
| Reconocer una alerta | Se guarda en una cola y se muestra como pendiente |
| Volver la red | Espera de 1 s a 10 s. Primero sube la cola y después baja el estado |
| Datos que ya no existen | En cada reconexión se baja una instantánea (máximo 200 alertas) y la caché se iguala con ella |
| Conexión muda | Si el servidor calla 50 s, se cierra y se reconecta |
| WebSocket bloqueado | Hay un refresco periódico por REST |

La instantánea existe porque un incremento no puede decir que una alerta ya no está. Al recrear la base en una demo, el navegador conservaba alertas borradas. La instantánea no pisa un cambio local más reciente ni una alerta que llegó en vivo después de pedirla.

Reconocer una alerta es idempotente. Un error permanente se descarta para no atascar la cola; uno transitorio espera y conserva el orden.

El token está en `localStorage` para poder abrir la app sin red. Un XSS podría leerlo. La sesión es corta y el servidor sigue siendo quien autoriza.

## 8. Aplicación móvil

Misma estrategia, con las piezas de la plataforma:

| Necesidad | Web | Móvil |
|---|---|---|
| Datos locales | IndexedDB | Memoria persistida en AsyncStorage |
| Token | `localStorage` | SecureStore (cifrado del sistema) |
| Cortes de red | `online` / `offline` | NetInfo y vuelta a primer plano |
| Acciones pendientes | Outbox | Outbox escrito en disco al momento |
| Gráficos | Recharts | SVG propio |

El push remoto avisa aunque la app esté cerrada. Si no hay token de Expo, la app muestra una notificación local al recibir la alerta por WebSocket. Expo Go, desde el SDK 53, no entrega push remoto en Android: ahí se ve la notificación local. El envío remoto está implementado en la API y en la app, y no se probó de punta a punta.

En un emulador con Android 17 y Expo Go se probaron el inicio de sesión, el mapa, el detalle y las alertas en vivo. No se probó en un teléfono físico, ni el modo avión ni las notificaciones en ese emulador.

Android 17 pide permiso de dispositivos cercanos para hablar con la red local. El cliente lo solicita antes de la primera petición cuando la API es una IP privada (`lib/localNetwork.ts`). El detalle de uso está en [SETUP.md](SETUP.md).

Tipos, WebSocket, muestreo y formato están copiados en `frontend/` y `mobile/`. Un paquete compartido exigía un monorepo. Cada proyecto compila solo.

## 9. Datos

| Tabla | Contenido | Índice que importa |
|---|---|---|
| `users` | Correo, hash, rol | Único por correo |
| `vehicles` | Dispositivo, placa, tanque | Único por `device_id` |
| `telemetry_readings` | Histórico | Único `(vehicle_id, recorded_at)` |
| `vehicle_states` | Último estado y predicción | Una fila por vehículo |
| `alerts` | Creación, reconocimiento, resolución | Una activa por vehículo y tipo |
| `push_tokens` | Tokens Expo | Único por token |

## 10. Pruebas

| Capa | Qué cubre | Cómo |
|---|---|---|
| Dominio, 94 | JWT, hash, predicción, histéresis, máscara, validación, simulador | xUnit, sin dependencias, reloj falso |
| API, 25 | Login, roles, ingesta, ciclo de una alerta, WebSocket por rol | API en memoria y PostgreSQL real (Testcontainers) |
| Web, 51 | Cola offline, caché, WebSocket, rutas y sesión | Vitest e IndexedDB simulado |
| Móvil, 28 | Cola, reinicio, caché, permiso de red local | Jest y AsyncStorage simulado |

Un test comprueba que la demo real genera la alerta entre 1 y 5 minutos. Otro comprueba que los vehículos del simulador son los de la API.

El backend trata las advertencias como errores. La web pasa oxlint. La revisión con las reglas «Sonar way» no deja avisos en TypeScript ni en C#, salvo las IP de ejemplo marcadas con `NOSONAR`.

## 11. Qué se dejó fuera

| Decisión | A cambio de | Siguiente paso |
|---|---|---|
| Sin refresh tokens | Volver a entrar al expirar | Tokens de refresco con revocación |
| Token en `localStorage` | Poder abrir sin red | Cookie `HttpOnly` |
| Una clave para todos los dispositivos | Un solo secreto | Clave por dispositivo |
| WebSocket en memoria | Sin infraestructura extra | Redis o un broker |
| Una tabla de histórico | Consultas simples | Particionar por fecha |
| Regresión lineal | Un cálculo explicable | Dar más peso a lo reciente |
| Lógica duplicada en web y móvil | Cada app compila sola | Un paquete compartido |
| Simulador HTTP | Demo sin broker | Ingesta por MQTT |
