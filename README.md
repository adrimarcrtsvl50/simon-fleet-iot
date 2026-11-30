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

- **JWT manual.** Firma HS256 con la plataforma, sin librerías de JWT. Rechaza `alg: none`, firmas alteradas y tokens vencidos.
- **Alertas predictivas.** Calcula la autonomía con los últimos 30 minutos y avisa por debajo de una hora, sin repetir la alerta.
- **Tiempo real.** Posiciones y alertas por WebSocket, con reconexión.
- **Privacidad.** El servidor enmascara el ID (`DEV-****-XC54`) y oculta las alertas a quien no es administrador.
- **Sin conexión.** La pantalla lee una base local. Lo hecho sin red se envía al reconectar.
- **Ingesta.** Un dispositivo puede reenviar su lote: la misma lectura no se guarda dos veces.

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
dotnet test backend            # 119 tests (los de integración requieren Docker)
cd frontend && npm test        # 51 tests
cd mobile && npm test          # 28 tests
```
