# Diseño técnico — Simon Fleet

Sistema de monitoreo IoT para flotas vehiculares: ingesta de telemetría, predicción de combustible,
alertas en tiempo real y clientes web y móvil que siguen funcionando sin conexión.

Este documento explica **qué se construyó, por qué así y a qué se renunció**. La guía para
ejecutarlo está en [SETUP.md](SETUP.md).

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

El backend se divide en cuatro proyectos:

| Proyecto | Responsabilidad | Dependencias |
|---|---|---|
| `SimonFleet.Core` | Lógica pura: JWT, hash de contraseñas, predicción de combustible, política de alertas, máscara de IDs, validación de lecturas | **Ninguna** (solo la BCL de .NET) |
| `SimonFleet.Api` | HTTP, WebSocket, persistencia, notificaciones | Core, EF Core, Npgsql |
| `SimonFleet.Simulator` | Flota simulada que envía telemetría por HTTP | Ninguna del servidor: es un «dispositivo» |
| `SimonFleet.Tests` | Tests unitarios y de integración | xUnit, Testcontainers |

Que `Core` no tenga ni un paquete NuGet es deliberado: demuestra que el JWT es realmente manual y
permite probar toda la lógica crítica sin base de datos, sin reloj real y sin red.

## 2. Stack y por qué

| Pieza | Elección | Por qué | Alternativa descartada |
|---|---|---|---|
| Backend | **C# / .NET 10**, Minimal API | Sugerido en la prueba; tipado fuerte, criptografía en la BCL, WebSockets nativos, `TimeProvider` para tests deterministas | Node/TypeScript: un solo lenguaje en todo el sistema, pero peor encaje con lo pedido |
| Base de datos | **PostgreSQL 17** | `ON CONFLICT` para ingesta idempotente, `date_bin` para agregar series temporales, índices parciales | SQLite: cero instalación, pero sin esas tres piezas habría que resolverlas en código |
| Acceso a datos | EF Core + SQL directo en dos puntos | EF para el 90 % (modelo, migraciones); SQL donde importa el rendimiento (inserción por lotes y muestreo del histórico) | Dapper en todo: más control, más código repetitivo |
| Tiempo real | **WebSocket nativo** | El enunciado pide WebSockets; el cliente es la API estándar del navegador y de React Native, sin librería | SignalR: reconexión y grupos resueltos, pero añade un protocolo y un cliente propios |
| Web | **React 19 + Vite** (SPA) | Un panel autenticado y *offline-first* no gana nada con renderizado en servidor, y el service worker es más simple en una SPA | Next.js: SSR innecesario aquí y más fricción con el modo offline |
| Caché web | **IndexedDB con Dexie** | Consultas por rango sobre series temporales y consultas reactivas (`useLiveQuery`) | `localStorage`: síncrono, ~5 MB y sin índices |
| Mapa | **MapLibre + OpenFreeMap** | Código abierto y sin clave de API: el evaluador no tiene que crear cuentas | Google Maps: requiere clave y facturación |
| Gráficos | Recharts | Declarativo, suficiente para dos series temporales | D3 directo: más control del necesario |
| Móvil | **Expo (React Native)** | Comparte lenguaje, tipos y lógica de sincronización con la web | — |

## 3. Autenticación

### 3.1 JWT manual

`SimonFleet.Core/Auth/JwtService.cs` emite y valida los tokens **sin ninguna librería de JWT**
(no se usa `JwtBearer` ni `System.IdentityModel.Tokens.Jwt`), solo con `HMACSHA256`,
`Base64Url` y `JsonDocument` de la BCL.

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
    A->>A: JwtService.Validate (pasos 1-4)
    A-->>C: 200 con la vista que corresponde a su rol
```

La validación sigue un orden pensado para no confiar en nada antes de tiempo:

1. **Estructura**: exactamente tres segmentos en base64url estricto y longitud máxima de 4 KB.
2. **Cabecera**: `alg` debe ser exactamente `HS256`. Esto bloquea `alg: none` y la confusión de
   algoritmos, los dos ataques clásicos contra validadores caseros.
3. **Firma**: se recalcula y se compara con `CryptographicOperations.FixedTimeEquals`
   (tiempo constante, sin fugas por temporización).
4. **Claims**, solo después de saber que el contenido es auténtico: `exp` obligatorio, `nbf`,
   `iss`, `aud` y un `role` conocido, con 30 s de tolerancia de reloj.

Un token inválido **nunca lanza una excepción**: `Validate` devuelve el motivo (`Expired`,
`InvalidSignature`…), de modo que una entrada maliciosa no puede provocar un error 500.

`ManualJwtAuthenticationHandler` es el único punto de contacto con ASP.NET Core: lee la cabecera,
llama a `JwtService` y traduce los claims a un `ClaimsPrincipal`. Así se usan las políticas de
autorización estándar (`RequireAuthorization("AdminOnly")`) sin reimplementarlas.

### 3.2 Otras decisiones de seguridad

- **Contraseñas**: PBKDF2-HMAC-SHA256, 600 000 iteraciones (recomendación OWASP), salt aleatorio
  por usuario. El número de iteraciones va guardado en el hash para poder subirlo sin migraciones.
- **Enumeración de usuarios**: el login responde lo mismo y tarda lo mismo exista o no el correo
  (se verifica contra un hash de relleno).
- **Fuerza bruta**: límite de intentos de login por IP.
- **Dispositivos**: no usan JWT sino un esquema aparte (`X-Device-Key`). Un token de usuario, aunque
  sea de administrador, no puede inyectar telemetría; una clave de dispositivo no puede leer nada.
- **WebSocket**: el navegador no permite cabeceras en el *handshake*, así que el cliente se
  autentica con su **primer mensaje** (`{"type":"auth","token":"…"}`) en menos de 5 s. Se descartó
  pasar el token en la URL porque acaba en logs e historiales. La conexión se corta cuando expira
  el token.
- **Secretos**: por configuración o variable de entorno; la API no arranca si el secreto JWT tiene
  menos de 32 caracteres.
- **Usuarios que dejan de existir**: un JWT es válido hasta que expira aunque su usuario se haya
  eliminado. Para las lecturas se acepta ese margen (es el precio de no consultar la base de datos
  en cada petición). Las operaciones que quedan ligadas al usuario, como reconocer una alerta,
  comprueban que siga existiendo y responden 401 para forzar un nuevo inicio de sesión. El
  WebSocket lo comprueba además una vez al conectar (una consulta por conexión, no por mensaje):
  así una sesión huérfana se descubre en cuanto el cliente se reconecta y no en mitad de una acción.
- **Usuarios de demostración con identificador estable**: su `id` no es aleatorio, se deriva del
  correo (SHA-256 con formato de UUID versión 8). Así, al recrear la base de datos
  (`docker compose down -v`) renacen con el mismo identificador y las sesiones abiertas siguen
  apuntando a un usuario que existe. Con identificadores aleatorios, repetir la demo dejaba esas
  sesiones huérfanas: el panel seguía mostrando datos, pero el primer «Reconocer» devolvía 401 y
  enviaba al login en mitad de la prueba sin conexión.

**Trade-off asumido — sin refresh tokens.** El token dura 60 minutos (8 horas en desarrollo, para
que una demo no se interrumpa). Al expirar hay que volver a iniciar sesión. Un sistema real
añadiría refresh tokens rotatorios con revocación; se dejó fuera para concentrar el esfuerzo en lo
que la prueba evalúa.

## 4. Alertas predictivas de combustible

**Requisito:** alertar si a un vehículo le queda menos de una hora de autonomía.

El cálculo vive en `SimonFleet.Core/Fuel/FuelPredictor.cs` y es una **función pura**: recibe
lecturas y devuelve una predicción, sin tocar reloj ni base de datos.

1. **Ventana**: se toman las lecturas de los últimos 30 minutos, contados desde la última lectura
   del vehículo (no desde el reloj del servidor, para que un lote que llega tarde se evalúe igual).
2. **Recarga**: si entre dos lecturas el combustible sube más del 5 % del tanque, lo anterior se
   descarta: ese historial ya no describe el consumo actual.
3. **Tasa de consumo**: pendiente de la recta de **mínimos cuadrados** sobre (tiempo, litros).
   Se prefirió a «primera lectura menos última» porque esa fórmula depende por completo de dos
   muestras ruidosas; la regresión usa todas.
4. **Autonomía**: `combustible actual / tasa de consumo`.

| Autonomía | Estado | Efecto |
|---|---|---|
| ≥ 1 h | `normal` | — |
| < 1 h | `warning` | Se crea la alerta |
| < 30 min | `critical` | La alerta existente se escala |
| consumo ≈ 0 | `idle` | Vehículo detenido: sin estimación |
| < 3 lecturas o < 5 min | `insufficientData` | Sin estimación |

`LowFuelAlertPolicy` decide qué hacer con la alerta y añade dos garantías:

- **Sin duplicados**: como mucho una alerta activa por vehículo. Lo impone además la base de datos
  con un índice único parcial (`WHERE resolved_at IS NULL`).
- **Histéresis**: la alerta se crea por debajo de 1 h pero solo se resuelve por encima de 1,2 h (o
  al detectar una recarga). Sin esa banda, un vehículo oscilando en torno a 1 h generaría una
  alerta nueva cada pocos segundos.

Flujo completo: lectura → se guarda → se recalcula la predicción → la política decide →
se persiste todo en **una transacción** → *después* de confirmarla se emite por WebSocket (solo a
administradores) y se encola la notificación push.

**Limitación conocida:** el modelo supone consumo lineal en la ventana. No conoce la ruta, la
pendiente ni la carga. Es deliberadamente simple y explicable; un siguiente paso sería ponderar
más las lecturas recientes o segmentar por tipo de trayecto.

## 5. Privacidad y roles

| | Administrador | Operador |
|---|---|---|
| ID de dispositivo | `DEV-8F3A-XC54` | `DEV-****-XC54` |
| Posición, velocidad, combustible | Sí | Sí |
| Autonomía y consumo estimados | Sí | No |
| Alertas (REST, WebSocket, push) | Sí | **No** (403) |

La regla de oro: **la privacidad se aplica en el servidor, no en la interfaz.** Hay un único punto
(`VehicleMapper.ToDto`) donde un vehículo se convierte en lo que ve el cliente, y lo usan tanto REST
como el hub de WebSocket. Un operador nunca recibe el ID real, ni mirando el tráfico de red. Los
tests de integración comprueban que el ID completo no aparece en ninguna parte de la respuesta.

En el cliente, ocultar la pestaña de alertas es solo comodidad. Además, al cerrar sesión se borra
la base local, y si entra un usuario distinto no hereda la caché del anterior.

## 6. Ingesta y resiliencia del backend

- **Idempotente**: índice único `(vehicle_id, recorded_at)` + `ON CONFLICT DO NOTHING`. Un
  dispositivo puede reenviar el mismo lote las veces que haga falta sin crear duplicados.
- **Aceptación parcial**: en un lote, las lecturas válidas se guardan y las inválidas se devuelven
  con su posición y motivo. Una lectura corrupta no bloquea para siempre la cola del dispositivo.
- **Proyección de último estado** (`vehicle_states`): el panel lee una fila por vehículo en lugar
  de recorrer millones de lecturas.
- **Histórico muestreado en la base de datos**: `date_bin` agrupa por intervalos, así que 24 horas
  devuelven como mucho 300 puntos.
- **Clientes lentos**: cada conexión WebSocket tiene una cola acotada; si se llena, ese cliente
  pierde los mensajes más antiguos en vez de frenar la ingesta o a los demás.
- **Servicios externos**: las notificaciones push salen por una cola en segundo plano; si Expo no
  responde, la ingesta ni se entera.
- **El simulador se comporta como un dispositivo real**: cada lectura queda en un búfer hasta que
  la API confirma haberla recibido. Si la API cae, acumula y reenvía en lotes al volver.

## 7. Estrategia offline (web)

**Idea central: IndexedDB es la fuente de verdad de la interfaz.** Los componentes solo leen de la
base local; la red se limita a mantenerla al día.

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

Por eso la aplicación no tiene «modo offline»: se comporta igual con o sin red. Sin conexión,
simplemente deja de actualizarse.

| Problema | Solución |
|---|---|
| Abrir la app sin red | Service worker (Workbox): precachea HTML, JS, CSS y el worker del mapa |
| Ver datos sin red | Flota, alertas e histórico en IndexedDB; la última hora de cada vehículo se precarga |
| Mapa sin red | Las teselas ya vistas quedan en caché (*CacheFirst*, 7 días) |
| Actuar sin red | **Outbox**: reconocer una alerta se guarda en una cola y se muestra como «pendiente de sincronizar» |
| Recuperar la conexión | Reconexión con espera exponencial y aleatoriedad (1 s → 10 s); al reconectar: primero se sube lo pendiente, luego se baja el estado |
| No perderse nada ni conservar lo que ya no existe | En cada (re)conexión se descarga una **instantánea** de flota y alertas y la caché se **reconcilia** con ella: lo que el servidor ya no tiene se borra. Después, los cambios llegan por WebSocket |
| Conexiones «zombis» | Latido de aplicación: si el servidor calla 50 s, se cierra y se reconecta |
| Datos viejos sin avisar | Indicador permanente: estado, antigüedad de los datos y cambios pendientes |
| WebSocket bloqueado (proxy) | Refresco periódico por REST como red de seguridad |

**Por qué instantánea y no «solo lo nuevo».** La primera versión pedía únicamente las alertas
modificadas desde la última sincronización. Era más eficiente, pero tenía un fallo que apareció al
reiniciar la base de datos en una demo: el servidor ya no tenía una alerta y el navegador la
conservaba para siempre, porque un incremento no puede comunicar que algo **dejó de existir**. La
instantánea sí. El coste es descargar como mucho 200 alertas por reconexión.

Instantánea y WebSocket viajan por canales distintos y pueden cruzarse, así que la reconciliación
respeta dos reglas: no borra una alerta que llegó en vivo después de pedir la instantánea, y no
sobrescribe una versión local más reciente que la recibida.

El reconocimiento de alertas es **idempotente en el servidor**, así que reenviar la cola nunca hace
daño. Un error permanente (la alerta ya no existe) se descarta para no bloquear la cola; uno
transitorio la detiene respetando el orden.

**Trade-off asumido — token en `localStorage`.** Es necesario para abrir la app sin conexión, pero
un XSS podría leerlo. Se mitiga con tokens cortos, sin HTML inyectado y con el servidor como única
autoridad. La alternativa (cookie `HttpOnly`) protege mejor el token pero complica el WebSocket y
el uso desde la app móvil.

## 8. Aplicación móvil

La app (Expo / React Native) replica el panel: mapa en vivo, lista de vehículos, detalle con
gráficos y, solo para administradores, alertas. Aplica **la misma estrategia que la web** con las
piezas equivalentes de la plataforma:

| Necesidad | Web | Móvil |
|---|---|---|
| Fuente de verdad local | IndexedDB (Dexie) | Almacén en memoria persistido en AsyncStorage |
| Token | `localStorage` | **SecureStore** (Keychain / Keystore, cifrado) |
| Detectar cortes | Eventos `online` / `offline` | NetInfo + `AppState` (al volver a primer plano se reconecta) |
| Acciones sin red | Outbox | Outbox, escrito en disco en el momento para sobrevivir al cierre de la app |
| Tiempo real | WebSocket + reconexión | El mismo cliente WebSocket |
| Gráficos | Recharts | SVG propio (`react-native-svg`), sin librería de gráficos |

**Notificaciones push.** Hay dos caminos y la app usa el mejor disponible:

1. **Push remoto.** La app registra su token Expo (`POST /api/push-tokens`) y el backend, al crear o
   escalar una alerta, la envía por el servicio Expo Push a los administradores, aunque la app esté
   cerrada. El envío va por una cola en segundo plano y los tokens dados de baja se eliminan solos.
2. **Notificación local (respaldo).** Si no hay token remoto, la propia app genera la notificación
   al recibir la alerta por WebSocket.

**Limitación honesta:** desde el SDK 53, Expo Go ya no admite push remoto en Android; requiere un
*development build* con un proyecto EAS. Por eso en Expo Go se ve el camino 2. El camino 1 está
implementado en ambos extremos, pero **no se pudo probar de punta a punta** en este entorno. La app
se verificó con comprobación de tipos, tests y, en un emulador con Android 17 y Expo Go, el inicio
de sesión, el mapa, el detalle con gráficos y las alertas con datos en vivo. No se probó en un
dispositivo físico, ni el modo sin conexión o las notificaciones en el emulador.

**Permiso de red local (Android 17).** Desde Android 17 el permiso de internet ya no alcanza para
hablar con equipos de la red local: hace falta `ACCESS_LOCAL_NETWORK`, que el usuario concede en un
diálogo. Sin él la conexión no se rechaza, simplemente nunca recibe respuesta, y la app parecería
estar sin red. Como la API de la demo vive en la red local, el cliente HTTP pide ese permiso antes
de la primera petición (`lib/localNetwork.ts`), solo si la dirección de la API es privada. Dos
detalles que salieron al probarlo en el emulador:

- En Expo Go la respuesta del diálogo no vuelve a JavaScript, así que no se espera esa promesa a
  ciegas: el diálogo también se da por cerrado cuando la app regresa a primer plano, y después se
  consulta el permiso real.
- Si el permiso se deniega, la petición se intenta igualmente (qué es «red local» lo decide Android
  según la red del dispositivo) y, si falla, el mensaje explica el permiso en lugar de un genérico
  «sin conexión».

**Trade-off — lógica duplicada.** Tipos, cliente WebSocket, muestreo y formato existen en `frontend/`
y en `mobile/`. Un paquete compartido evitaría la duplicación a cambio de configurar un monorepo
(Metro y Vite resuelven dependencias de forma distinta); se priorizó que cada proyecto compile solo.

## 9. Modelo de datos

| Tabla | Contenido | Índices relevantes |
|---|---|---|
| `users` | Correo, hash de contraseña, rol | único por correo |
| `vehicles` | ID de dispositivo, placa, nombre, capacidad del tanque | único por `device_id` |
| `telemetry_readings` | Histórico de lecturas | único `(vehicle_id, recorded_at DESC)`: idempotencia y consultas recientes |
| `vehicle_states` | Último estado y predicción de cada vehículo | clave primaria = vehículo |
| `alerts` | Alertas con sus fechas de creación, reconocimiento y resolución | único parcial: una activa por vehículo y tipo |
| `push_tokens` | Tokens Expo de los móviles | único por token |

## 10. Estrategia de pruebas

| Capa | Qué se prueba | Cómo |
|---|---|---|
| Dominio (94 tests) | JWT (firma alterada, `alg: none`, expiración…), hash, predicción, histéresis, máscara, validación, simulador, identificador estable de los usuarios de demostración | xUnit sin dependencias, reloj falso |
| API (25 tests) | Login, roles, ingesta idempotente, ciclo completo de una alerta, sesiones huérfanas (REST y WebSocket) y sesiones que sobreviven a recrear la base de datos, WebSocket por rol | API real en memoria + **PostgreSQL real** (Testcontainers) |
| Web (51 tests) | Outbox, reconciliación de la caché, cliente WebSocket, rutas protegidas, sesión | Vitest, `fake-indexeddb`, WebSocket simulado |
| Móvil (28 tests) | Outbox, persistencia tras reinicio, reconciliación de la caché, telemetría, permiso de red local | Jest (`jest-expo`) con AsyncStorage simulado |

Dos tests merecen mención: uno comprueba que **la configuración real de la demo** dispara la
alerta entre 1 y 5 minutos tras arrancar, y otro que los vehículos del simulador coinciden con los
registrados en la API. Si alguien rompe el escenario del video, los tests fallan.

**Análisis estático.** Además del compilador en modo estricto (en el backend las advertencias son
errores) y de oxlint en la web, el código se revisó con las reglas del perfil «Sonar way» de
SonarQube: TypeScript de web y móvil y C# del backend quedan sin avisos. Las únicas excepciones
están marcadas con `NOSONAR` y son las direcciones IP de ejemplo de una prueba.

## 11. Trade-offs y trabajo futuro

| Decisión | Se ganó | Se perdió | Siguiente paso |
|---|---|---|---|
| Sin refresh tokens | Simplicidad | Re-login al expirar | Refresh rotatorio con revocación |
| Token en `localStorage` | Abrir sin conexión | Exposición ante XSS | Cookie `HttpOnly` + CSP estricta |
| Clave de dispositivo compartida | Un solo secreto | No se puede revocar un dispositivo | Clave o certificado por dispositivo |
| Hub WebSocket en memoria | Sin infraestructura extra | No escala a varias instancias | Redis pub/sub o broker |
| Histórico en una sola tabla | Simplicidad | Crece sin límite | Particionado por fecha o TimescaleDB |
| Regresión lineal | Explicable y comprobable | Ignora ruta y carga | Ponderar lecturas recientes |
| Lógica de sincronización duplicada entre web y móvil | Builds independientes | Dos copias que mantener | Paquete compartido en un monorepo |
| Simulador en lugar de MQTT | Demo sin broker | No es el protocolo habitual en IoT | Ingesta por MQTT |
