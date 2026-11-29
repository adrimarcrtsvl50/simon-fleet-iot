# Simon Fleet — Monitoreo IoT de flotas vehiculares

Prueba técnica Full Stack (Desarrollador II) para Simon Movilidad.

Sistema que recibe telemetría de vehículos (GPS, combustible, temperatura), **predice cuándo se
quedarán sin combustible** y lo muestra en vivo en un panel web que **sigue funcionando sin conexión**.

| | |
|---|---|
| **Backend** | C# / .NET 10 · PostgreSQL · WebSockets · JWT validado a mano |
| **Web** | React + Vite (PWA) · MapLibre · IndexedDB |
| **Móvil** | Expo (React Native) |

## Empezar

```bash
docker compose up -d --build
```

Abre http://localhost:8080. Usuarios de demostración y demás detalles en **[SETUP.md](SETUP.md)**.

## Documentación

- **[DESIGN.md](DESIGN.md)** — arquitectura, decisiones y trade-offs: autenticación, alertas
  predictivas y estrategia offline.
- **[SETUP.md](SETUP.md)** — despliegue local, tests y cómo probar el modo offline.

## Qué hace

- **Autenticación JWT manual.** Firma y validación HS256 con primitivas de la plataforma, sin
  librerías de JWT. Rechaza `alg: none`, firmas alteradas y tokens expirados.
- **Alertas predictivas.** Estima la autonomía por regresión lineal sobre los últimos 30 minutos y
  avisa cuando queda menos de una hora. Con histéresis para no generar alertas repetidas.
- **Tiempo real.** Posiciones y alertas por WebSocket, con reconexión automática.
- **Privacidad.** Los IDs de dispositivo se enmascaran (`DEV-****-XC54`) y las alertas se ocultan
  para quien no es administrador, **en el servidor**.
- **Offline.** La interfaz lee de una base local; las acciones hechas sin red se guardan en una
  cola y se envían al reconectar.
- **Ingesta resistente.** Idempotente y por lotes: un dispositivo que estuvo sin conexión reenvía
  su búfer sin crear duplicados.

## Estructura

```
backend/
  src/SimonFleet.Core/        Lógica pura, sin dependencias externas
  src/SimonFleet.Api/         API REST, WebSocket y persistencia
  src/SimonFleet.Simulator/   Flota simulada
  tests/SimonFleet.Tests/     Tests unitarios y de integración
frontend/                     Aplicación web
mobile/                       Aplicación móvil
docker-compose.yml            Demo completa
```

## Tests

```bash
dotnet test backend            # 114 tests (los de integración requieren Docker)
cd frontend && npm test        # 51 tests
cd mobile && npm test          # 10 tests
```
