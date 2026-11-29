import { api } from '../api/client'
import { db, getMeta, META, setMeta } from '../db/fleetDb'
import type { Reading, ServerMessage, TelemetryPoint, Vehicle } from '../types'
import { connectionStore } from './connectionStore'
import { flushOutbox } from './outbox'

const HISTORY_MAX_POINTS = 300
const TELEMETRY_RETENTION_MS = 25 * 60 * 60 * 1000
const PREFETCH_RANGE_MS = 60 * 60 * 1000
const PREFETCH_MAX_VEHICLES = 20

export function toTelemetryPoint(vehicleId: string, reading: Reading): TelemetryPoint {
  return {
    vehicleId,
    t: new Date(reading.recordedAt).getTime(),
    latitude: reading.latitude,
    longitude: reading.longitude,
    speedKmh: reading.speedKmh,
    fuelLiters: reading.fuelLiters,
    temperatureC: reading.temperatureC,
  }
}

async function markSynced(): Promise<void> {
  const now = Date.now()
  await setMeta(META.lastSyncAt, now)
  connectionStore.set({ lastSyncAt: now })
}

/** Carga en memoria la fecha de la última sincronización guardada (para mostrarla al abrir sin red). */
export async function restoreLastSync(): Promise<void> {
  connectionStore.set({ lastSyncAt: (await getMeta<number>(META.lastSyncAt)) ?? null })
}

/** Reemplaza la flota local por la del servidor. */
export async function syncVehicles(): Promise<void> {
  const vehicles = await api.vehicles()

  await db.transaction('rw', [db.vehicles, db.telemetry], async () => {
    await db.vehicles.clear()
    await db.vehicles.bulkPut(vehicles)
    await db.telemetry.bulkPut(latestPoints(vehicles))
  })
  await markSynced()
}

/**
 * Sincronización por deltas: solo pide las alertas modificadas desde el cursor. El cursor es una
 * fecha del SERVIDOR (el `updatedAt` más reciente recibido), así que no depende del reloj del cliente.
 */
export async function syncAlerts(): Promise<void> {
  const cursor = await getMeta<string>(META.alertsCursor)
  const alerts = await api.alerts(cursor)
  if (alerts.length === 0) return

  await db.alerts.bulkPut(alerts)
  const newest = alerts.reduce((max, alert) => (alert.updatedAt > max ? alert.updatedAt : max), cursor ?? '')
  await setMeta(META.alertsCursor, newest)
}

/** Descarga el histórico de un vehículo y lo fusiona con lo que ya hay guardado. */
export async function syncHistory(vehicleId: string, rangeMs: number): Promise<void> {
  const to = new Date()
  const from = new Date(to.getTime() - rangeMs)
  const readings = await api.history(vehicleId, from, to, HISTORY_MAX_POINTS)

  await db.telemetry.bulkPut(readings.map((reading) => toTelemetryPoint(vehicleId, reading)))
}

/**
 * Puesta al día completa. Se ejecuta al iniciar sesión y cada vez que se recupera la conexión:
 * primero sube lo pendiente (para no pisar acciones locales) y luego baja el estado actual.
 */
export async function syncAll(isAdmin: boolean): Promise<void> {
  if (isAdmin) await flushOutbox()
  await syncVehicles()
  if (isAdmin) await syncAlerts()
  await prefetchRecentHistory()
  await pruneTelemetry()
}

/**
 * Descarga por adelantado la última hora de cada vehículo, para que sus gráficos estén disponibles
 * sin conexión aunque el usuario nunca los haya abierto. Se limita a los primeros vehículos para no
 * lanzar cientos de peticiones en flotas grandes; el resto se descarga al abrir su detalle.
 */
export async function prefetchRecentHistory(): Promise<void> {
  const vehicleIds = await db.vehicles.limit(PREFETCH_MAX_VEHICLES).primaryKeys()

  for (const vehicleId of vehicleIds) {
    // Un fallo aislado no interrumpe el resto: el gráfico de ese vehículo usará lo que ya tenga.
    await syncHistory(vehicleId, PREFETCH_RANGE_MS).catch(() => {})
  }
}

/** Aplica a la base local un mensaje recibido en vivo por WebSocket. */
export async function applyServerMessage(message: ServerMessage): Promise<void> {
  switch (message.type) {
    case 'vehicle':
      await db.transaction('rw', [db.vehicles, db.telemetry], async () => {
        await db.vehicles.put(message.vehicle)
        await db.telemetry.bulkPut(latestPoints([message.vehicle]))
      })
      await markSynced()
      break

    case 'alert':
      await db.alerts.put(message.alert)
      break

    default:
      break
  }
}

/** Mantiene acotado el almacenamiento local: los gráficos nunca muestran más de 24 horas. */
export async function pruneTelemetry(now: number = Date.now()): Promise<void> {
  const cutoff = now - TELEMETRY_RETENTION_MS
  await db.telemetry.filter((point) => point.t < cutoff).delete()
}

function latestPoints(vehicles: Vehicle[]): TelemetryPoint[] {
  return vehicles.flatMap((vehicle) =>
    vehicle.lastReading ? [toTelemetryPoint(vehicle.id, vehicle.lastReading)] : [],
  )
}
