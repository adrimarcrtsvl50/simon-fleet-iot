# Diseño Técnico — Monitoreo IoT de Flotas Vehiculares

## 1. Stack Propuesto
- **Backend:** API REST + WebSockets con persistencia en PostgreSQL o SQLite.
- **Frontend Web:** Dashboard interactivo con mapa en vivo, gráficos históricos de velocidad y combustible, y caché offline (`IndexedDB` / `localStorage`).

## 2. Decisiones y Trade-offs
- **JWT Manual:** Se construye (`header.payload.signature` con `HMAC-SHA256`) y valida manualmente (firma, formato y expiración `exp`) sin usar librerías externas de JWT, reduciendo dependencias a costa de mantener cuidadosamente las validaciones de claims y reloj.
- **Alertas Predictivas de Combustible (< 1h autonomía):** Se calcula la autonomía restante a partir del nivel actual y la tasa de consumo; dispara alerta cuando `autonomia_horas < 1` y solo se expone en el panel de alertas a usuarios con rol `admin`.
- **Privacidad y Roles:** Los identificadores de dispositivos se enmascaran (ej. `DEV-****-XC54`) para usuarios no administradores.
- **Estrategia Offline:** Se persisten lecturas, vehículos y alertas en caché local para seguir consultando información ante cortes de red y sincronizar al recuperar conexión.