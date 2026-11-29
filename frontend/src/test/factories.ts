import type { Alert, Session, Vehicle } from '../types'

/**
 * Las lecturas de prueba son siempre recientes. Con una fecha fija, los tests que pasan por la
 * limpieza de telemetría antigua empezarían a fallar al día siguiente de escribirlos.
 */
export const RECENT_READING_AT = new Date(Date.now() - 60_000).toISOString()

export function makeVehicle(overrides: Partial<Vehicle> = {}): Vehicle {
  return {
    id: 'vehicle-1',
    deviceId: 'DEV-8F3A-XC54',
    plate: 'JKL-512',
    name: 'Van 02',
    tankCapacityLiters: 70,
    lastReading: {
      recordedAt: RECENT_READING_AT,
      latitude: 4.65,
      longitude: -74.06,
      speedKmh: 42,
      fuelLiters: 35,
      temperatureC: 88,
    },
    prediction: { status: 'normal', consumptionRateLph: 7.5, autonomyHours: 4.6 },
    ...overrides,
  }
}

export function makeAlert(overrides: Partial<Alert> = {}): Alert {
  return {
    id: 'alert-1',
    vehicleId: 'vehicle-1',
    vehicleName: 'Camión 01',
    plate: 'WTR-407',
    deviceId: 'DEV-9K2M-TR07',
    type: 'lowFuelPredicted',
    severity: 'warning',
    message: 'Autonomía estimada de 55 min.',
    autonomyHours: 0.92,
    fuelLiters: 33,
    createdAt: '2026-11-27T12:00:00+00:00',
    updatedAt: '2026-11-27T12:00:00+00:00',
    acknowledgedAt: null,
    resolvedAt: null,
    ...overrides,
  }
}

export function makeSession(role: 'admin' | 'user' = 'admin'): Session {
  return {
    accessToken: `token-${role}`,
    expiresAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
    user: { id: `id-${role}`, email: `${role}@simonfleet.test`, role },
  }
}
