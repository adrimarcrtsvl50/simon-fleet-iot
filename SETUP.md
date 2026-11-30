# Guía de despliegue local

## 1. Requisitos

| Para | Necesitas |
|---|---|
| Ejecutar la demo completa | [Docker Desktop](https://www.docker.com/products/docker-desktop/) en marcha |
| Desarrollar o ejecutar los tests del backend | [.NET SDK 10](https://dotnet.microsoft.com/download) + Docker (los tests de integración levantan PostgreSQL) |
| Desarrollar o ejecutar los tests de la web | [Node.js 22 o superior](https://nodejs.org/) |

## 2. Arranque rápido (todo con Docker)

```bash
git clone https://github.com/adrimarcrtsvl50/simon-fleet-iot.git
cd simon-fleet-iot
docker compose up -d --build
```

La primera vez tarda unos minutos (descarga imágenes y compila). Después:

| Servicio | Dirección |
|---|---|
| **Aplicación web** | http://localhost:8080 |
| API | http://localhost:5080 |
| Documentación interactiva de la API | http://localhost:5080/scalar |
| Estado de la API | http://localhost:5080/health |
| PostgreSQL | `localhost:5432` (base `simonfleet`, usuario `fleet`) |

El simulador arranca solo: envía 30 minutos de historia y después una lectura por vehículo cada
5 segundos.

### Usuarios de demostración

| Rol | Correo | Contraseña |
|---|---|---|
| Administrador | `admin@simonfleet.test` | `Admin#2026` |
| Operador | `operador@simonfleet.test` | `Operador#2026` |

Se crean al arrancar a partir de `backend/src/SimonFleet.Api/appsettings.Development.json`.
Son credenciales de demostración: no existen fuera del entorno `Development`.

### Qué ver en la demo

1. **Roles.** Entra como administrador y como operador (en otra ventana o en incógnito). El operador
   ve los IDs enmascarados (`DEV-****-TR07`), no tiene pestaña *Alertas* y no ve la autonomía.
2. **Alerta predictiva.** El «Camión 01» arranca con ~62 minutos de autonomía. En unos **2 minutos**
   baja de 1 hora: aparece un aviso en la sesión del administrador y el contador en *Alertas*.
3. **Offline.** Ver la sección 6.

Para repetir la demo desde cero (borra los datos):

```bash
docker compose down -v
docker compose up -d
```

No hace falta cerrar el navegador ni volver a iniciar sesión: los usuarios de demostración se
recrean con el mismo identificador, así que las ventanas abiertas se reconectan y se ponen al día
solas.

## 3. Modo desarrollo

Levanta solo la base de datos en Docker y ejecuta el resto en tu máquina:

```bash
docker compose up -d postgres
```

**API** (http://localhost:5080; aplica migraciones y datos de demostración al arrancar):

```bash
dotnet run --project backend/src/SimonFleet.Api
```

**Simulador** (en otra terminal):

```bash
dotnet run --project backend/src/SimonFleet.Simulator
```

**Web** (http://localhost:5173, con recarga en caliente):

```bash
cd frontend
npm install
npm run dev
```

> El service worker solo se activa en la versión compilada. Para probar el modo offline completo usa
> Docker (puerto 8080) o `npm run build && npm run preview` (puerto 4173).

## 4. Aplicación móvil (Expo)

Necesitas Node.js y, en el teléfono, la app **Expo Go** (Android o iOS). El teléfono y el equipo
deben estar en la **misma red wifi**, y la demo de Docker debe estar en marcha.

```bash
cd mobile
npm install
npx expo start
```

Escanea el código QR con Expo Go (Android) o con la cámara (iOS). Los usuarios son los mismos de la
demo web.

- **Dirección de la API.** La app usa sola la IP del equipo que ejecuta `expo start`, con el puerto
  5080. Para indicar otra, define `EXPO_PUBLIC_API_URL` antes de arrancar:
  `EXPO_PUBLIC_API_URL=http://192.168.1.50:5080 npx expo start` (bash) o
  `$env:EXPO_PUBLIC_API_URL="http://192.168.1.50:5080"; npx expo start` (PowerShell).
- **Si no conecta**, el cortafuegos de Windows suele estar bloqueando el puerto 5080: permite el
  acceso a Docker en redes privadas.
- **Emulador de Android.** `npx expo start --android` abre la app en el emulador y no hace falta
  configurar nada más. `http://10.0.2.2:5080` también sirve como dirección de la API.
- **Android 17 o superior.** Al iniciar sesión por primera vez, Android pregunta si la app puede
  conectarse a **dispositivos cercanos**: responde *Permitir*. La API de la demo está en tu red local
  y, sin ese permiso, Android descarta la conexión sin dar error. Si lo denegaste, actívalo en
  Ajustes → Apps → Expo Go → Permisos → Dispositivos cercanos.
- **Offline.** Activa el modo avión: la flota, los gráficos y las alertas siguen visibles; lo que
  reconozcas queda pendiente y se envía al volver la conexión.
- **Notificaciones.** En Expo Go llegan como notificación local cuando la app recibe la alerta. El
  push remoto (con la app cerrada) requiere un *development build* y un proyecto EAS; ver DESIGN.md.

Tests y tipos:

```bash
npm test
npm run typecheck
```

## 5. Tests

**Backend** — 119 tests. Los de integración necesitan Docker en marcha:

```bash
dotnet test backend
```

Solo los unitarios (sin Docker):

```bash
dotnet test backend --filter "FullyQualifiedName~Unit"
```

**Web** — 51 tests, más análisis estático y comprobación de tipos:

```bash
cd frontend
npm test
npm run lint
npm run typecheck
```

## 6. Cómo probar el modo offline

Con la demo en Docker y la sesión iniciada como **administrador** en http://localhost:8080:

**A. Sin servidor** (el caso más claro para una demostración)

1. Espera a que exista una alerta y, en *Flota*, abre el detalle de un vehículo.
2. Detén la API: `docker compose stop api`
3. El indicador pasa a **Reconectando…** y aparece el aviso de datos guardados.
4. Recarga la página sin salir de *Flota*: la lista, el mapa y los gráficos siguen ahí.
5. Ve a *Alertas* y pulsa **Reconocer**: queda como «pendiente de sincronizar».
6. Arranca la API: `docker compose start api`
7. En unos segundos (10 como mucho, que es el tope de la espera entre reintentos) el indicador
   vuelve a **En línea** y la alerta pasa a «Reconocida» sola.

**B. Sin red en absoluto**

En las herramientas de desarrollo del navegador (F12) → *Network* → **Offline**, y recarga. La
aplicación abre igual porque el service worker la tiene en caché.

**C. Resiliencia del dispositivo**

Con la API detenida, mira los logs del simulador (`docker compose logs -f simulator`): acumula
lecturas en su búfer. Al arrancar la API las reenvía en lotes y el histórico no tiene huecos.

## 7. Configuración

La demo arranca con las claves que ya trae `docker-compose.yml`: la base usa `fleet_dev_password`, el token `dev-only-jwt-secret-change-me-0123456789abcdef` y los vehículos `dev-only-device-key-0123456789`. Para usar otras, crea un archivo `.env` en la raíz, junto a ese archivo. Ese archivo no se sube.

| Variable | Uso |
|---|---|
| `POSTGRES_PASSWORD` | Contraseña de la base de datos |
| `JWT_SECRET` | Clave HS256 con la que se firman los tokens (mínimo 32 caracteres) |
| `DEVICE_KEY` | Clave con la que los dispositivos envían telemetría (mínimo 16 caracteres) |
| `PUBLIC_API_URL` | Dirección de la API vista desde el navegador (por defecto `http://localhost:5080`) |

La API lee su configuración de `appsettings.json`; cualquier valor se puede sobreescribir con
variables de entorno usando `__` como separador (por ejemplo `Jwt__LifetimeMinutes=30`).

Parámetros del cálculo predictivo (sección `FuelPrediction`): ventana (`Window`, 30 min), umbral de
alerta (`AlertThresholdHours`, 1), umbral crítico (`CriticalThresholdHours`, 0.5) y umbral de
resolución (`ResolveThresholdHours`, 1.2).

## 8. Problemas frecuentes

| Síntoma | Solución |
|---|---|
| `port is already allocated` | Otro programa usa el puerto 5432, 5080 u 8080. Ciérralo o cambia el puerto en `docker-compose.yml`. |
| Los tests de integración fallan al empezar | Docker Desktop no está en marcha. |
| La web muestra «Reconectando…» | La API no está corriendo: `docker compose ps` y `docker compose logs api`. |
| El mapa aparece gris | Sin conexión y sin teselas en caché para esa zona; los marcadores y los datos siguen funcionando. |
| Cambié código y Docker sigue igual | Reconstruye: `docker compose up -d --build`. |
