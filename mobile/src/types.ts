/**
 * Contratos de la API (mismos nombres que devuelve el backend).
 * Copia de frontend/src/types.ts: web y móvil comparten contrato pero se compilan por separado.
 */

export type Role = 'admin' | 'user'

export interface User {
  id: string
  email: string
  role: Role
}

export interface Session {
  accessToken: string
  expiresAt: string
  user: User
}

export interface Reading {
  recordedAt: string
  latitude: number
  longitude: number
  speedKmh: number
  fuelLiters: number
  temperatureC: number
}

export type FuelStatus = 'insufficientData' | 'idle' | 'normal' | 'warning' | 'critical'

/** Resultado del cálculo predictivo. El servidor solo lo envía a administradores. */
export interface Prediction {
  status: FuelStatus
  consumptionRateLph: number | null
  autonomyHours: number | null
}

export interface Vehicle {
  id: string
  /** Enmascarado por el servidor (DEV-****-XC54) si el usuario no es administrador. */
  deviceId: string
  plate: string
  name: string
  tankCapacityLiters: number
  lastReading: Reading | null
  prediction: Prediction | null
}

export type AlertSeverity = 'warning' | 'critical'

export interface Alert {
  id: string
  vehicleId: string
  vehicleName: string
  plate: string
  deviceId: string
  type: 'lowFuelPredicted'
  severity: AlertSeverity
  message: string
  autonomyHours: number | null
  fuelLiters: number | null
  createdAt: string
  updatedAt: string
  acknowledgedAt: string | null
  resolvedAt: string | null
}

/** Mensajes que el servidor envía por WebSocket. */
export type ServerMessage =
  | { type: 'ready'; role: Role }
  | { type: 'pong' }
  | { type: 'vehicle'; vehicle: Vehicle }
  | { type: 'alert'; alert: Alert }

/** Punto del histórico tal como se guarda en la caché local (tiempo en milisegundos). */
export interface TelemetryPoint {
  vehicleId: string
  t: number
  latitude: number
  longitude: number
  speedKmh: number
  fuelLiters: number
  temperatureC: number
}

/** Acción hecha sin conexión que espera a enviarse al servidor. */
export interface OutboxItem {
  id?: number
  kind: 'ackAlert'
  alertId: string
  createdAt: string
  attempts: number
}
