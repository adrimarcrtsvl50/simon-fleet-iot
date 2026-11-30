# Guía de despliegue local

## 1. Requisitos

| Para | Necesitas |
|---|---|
| La demo completa | [Docker Desktop](https://www.docker.com/products/docker-desktop/) en marcha |
| El backend y sus tests | [.NET SDK 10](https://dotnet.microsoft.com/download) y Docker |
| La web, el móvil y sus tests | [Node.js 22 o superior](https://nodejs.org/) |

## 2. Arranque

```bash
git clone https://github.com/adrimarcrtsvl50/simon-fleet-iot.git
cd simon-fleet-iot
docker compose up -d --build
```

La primera vez tarda unos minutos.

| Servicio | Dirección |
|---|---|
| Aplicación web | http://localhost:8080 |
| API | http://localhost:5080 |
| Documentación de la API | http://localhost:5080/scalar |
| Estado de la API | http://localhost:5080/health |
| PostgreSQL | `localhost:5432`, base `simonfleet`, usuario `fleet` |

El simulador envía 30 minutos de historia y después una lectura por vehículo cada 5 segundos.

| Rol | Correo | Contraseña |
|---|---|---|
| Administrador | `admin@simonfleet.test` | `Admin#2026` |
| Operador | `operador@simonfleet.test` | `Operador#2026` |

Estas cuentas solo existen en el entorno `Development`.

Qué mirar:

1. Entra como administrador y, en otra ventana, como operador. El operador ve `DEV-****-TR07`, sin pestaña Alertas y sin autonomía.
2. El Camión 01 empieza con unos 62 minutos. En unos 2 minutos baja de una hora y el administrador recibe el aviso.
3. El modo sin conexión está en la sección 6.

Para vaciar los datos y repetir la demo:

```bash
docker compose down -v
docker compose up -d
```

Las ventanas abiertas siguen válidas: los usuarios de demostración vuelven con el mismo identificador.

## 3. Desarrollo

Solo la base de datos en Docker:

```bash
docker compose up -d postgres
```

API, en http://localhost:5080. Al arrancar aplica migraciones y datos de demostración.

```bash
dotnet run --project backend/src/SimonFleet.Api
```

Simulador, en otra terminal:

```bash
dotnet run --project backend/src/SimonFleet.Simulator
```

Web, en http://localhost:5173:

```bash
cd frontend
npm install
npm run dev
```

El service worker solo está en la versión compilada. Para probar sin conexión usa Docker (puerto 8080) o `npm run build && npm run preview` (puerto 4173).

## 4. Móvil

Hace falta Node.js, la app Expo Go y la demo de Docker en marcha. El teléfono y el equipo van en la misma red wifi.

```bash
cd mobile
npm install
npx expo start
```

Escanea el QR con Expo Go (Android) o con la cámara (iOS). Los usuarios son los de la web.

- La app usa la IP del equipo que ejecuta `expo start`, puerto 5080. Para otra dirección: `EXPO_PUBLIC_API_URL=http://192.168.1.50:5080 npx expo start` (bash) o `$env:EXPO_PUBLIC_API_URL="http://192.168.1.50:5080"; npx expo start` (PowerShell).
- Si no conecta, permite el puerto 5080 en el cortafuegos de Windows, en redes privadas.
- En el emulador: `npx expo start --android`. También vale `http://10.0.2.2:5080`.
- En Android 17, al entrar, elige Permitir en dispositivos cercanos. Sin ese permiso la API local no responde. Si lo negaste: Ajustes → Apps → Expo Go → Permisos → Dispositivos cercanos.
- En modo avión siguen la flota, los gráficos y las alertas. Lo que reconozcas se envía al volver la red.
- En Expo Go la alerta llega como notificación local. El push con la app cerrada pide un development build; está descrito en [DESIGN.md](DESIGN.md).

```bash
npm test
npm run typecheck
```

## 5. Tests

Backend, 119 tests. Los de integración necesitan Docker. Archivos en [`backend/tests/SimonFleet.Tests`](backend/tests/SimonFleet.Tests):

```bash
dotnet test backend
```

Solo unitarios, sin Docker. Están en [`backend/tests/SimonFleet.Tests/Unit`](backend/tests/SimonFleet.Tests/Unit):

```bash
dotnet test backend --filter "FullyQualifiedName~Unit"
```

Web, 51 tests. Archivos en [`frontend/src/auth/auth.test.tsx`](frontend/src/auth/auth.test.tsx), [`frontend/src/lib/lib.test.ts`](frontend/src/lib/lib.test.ts), [`frontend/src/sync/fleetSync.test.ts`](frontend/src/sync/fleetSync.test.ts), [`frontend/src/sync/outbox.test.ts`](frontend/src/sync/outbox.test.ts) y [`frontend/src/sync/realtime.test.ts`](frontend/src/sync/realtime.test.ts):

```bash
cd frontend
npm test
npm run lint
npm run typecheck
```

Cobertura de la web. La tabla es la misma que muestra Jasmine en Angular: `% Stmts`, `% Branch`, `% Funcs` y `% Lines`. La fila `All files` es el total. Hay que ejecutarlo dentro de `frontend`:

```bash
cd frontend
npx vitest run --coverage
```

Móvil, 28 tests. Archivos en [`mobile/src/sync/fleetSync.test.ts`](mobile/src/sync/fleetSync.test.ts) y [`mobile/src/lib/localNetwork.test.ts`](mobile/src/lib/localNetwork.test.ts):

```bash
cd mobile
npm test
```

## 6. Probar sin conexión

Entra como administrador en http://localhost:8080.

**A. Sin servidor**

1. Espera una alerta y abre el detalle de un vehículo en Flota.
2. `docker compose stop api`
3. El indicador pasa a Reconectando… y avisa que los datos están guardados.
4. Recarga sin salir de Flota: lista, mapa y gráficos siguen.
5. En Alertas pulsa Reconocer: queda pendiente de sincronizar.
6. `docker compose start api`
7. En 10 segundos como máximo vuelve a En línea y la alerta pasa a Reconocida.

**B. Sin red**

En el navegador, F12 → Network → Offline, y recarga. La aplicación abre porque el service worker la tiene en caché.

**C. El dispositivo**

Con la API detenida, `docker compose logs -f simulator` muestra el búfer. Al arrancar la API las lecturas se reenvían y el histórico no queda con huecos.

## 7. Configuración

La demo arranca con las claves que ya trae `docker-compose.yml`: la base usa `fleet_dev_password`, el token `dev-only-jwt-secret-change-me-0123456789abcdef` y los vehículos `dev-only-device-key-0123456789`. Para usar otras, crea un archivo `.env` en la raíz, junto a ese archivo. Ese archivo no se sube.

| Variable | Uso |
|---|---|
| `POSTGRES_PASSWORD` | Contraseña de la base |
| `JWT_SECRET` | Firma HS256, mínimo 32 caracteres |
| `DEVICE_KEY` | Clave de telemetría, mínimo 16 caracteres |
| `PUBLIC_API_URL` | API vista por el navegador. Por defecto `http://localhost:5080` |

Cualquier valor de `appsettings.json` se puede sustituir con variables de entorno y `__` como separador, por ejemplo `Jwt__LifetimeMinutes=30`.

La predicción (`FuelPrediction`) usa una ventana de 30 min, alerta por debajo de 1 h, crítico por debajo de 0,5 h y cierre por encima de 1,2 h.

## 8. Problemas frecuentes

| Síntoma | Solución |
|---|---|
| `port is already allocated` | El puerto 5432, 5080 u 8080 está ocupado. Ciérralo o cámbialo en `docker-compose.yml`. |
| `failed to connect to the docker API` o `dockerDesktopLinuxEngine` | Docker Desktop está cerrado y no encuentra el motor. Ábrelo, espera a que el icono de la ballena termine de iniciar y vuelve a ejecutar `docker compose up -d --build`. |
| Fallan los tests de integración | Abre Docker Desktop. |
| La web dice Reconectando… | Revisa `docker compose ps` y `docker compose logs api`. |
| El mapa sale gris | No hay teselas en caché para esa zona. Los marcadores y los datos siguen. |
| Docker no refleja un cambio | `docker compose up -d --build`. |
