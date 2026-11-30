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

/** Reemplaza la flota local por la del servidor, incluida la telemetría de vehículos que ya no existen. */
export async function syncVehicles(): Promise<void> {
  const vehicles = await api.vehicles()
  const currentIds = new Set(vehicles.map((vehicle) => vehicle.id))

  await db.transaction('rw', [db.vehicles, db.telemetry], async () => {
    await db.vehicles.clear()
    await db.vehicles.bulkPut(vehicles)
    await db.telemetry.filter((point) => !currentIds.has(point.vehicleId)).delete()
    await db.telemetry.bulkPut(latestPoints(vehicles))
  })
  await markSynced()
}

/** Momento (reloj local) en que llegó en vivo cada alerta; solo importa mientras hay una descarga en curso. */
const liveAlertReceivedAt = new Map<string, number>()

/**
 * Reconcilia las alertas locales con una **instantánea** del servidor: lo que el servidor ya no
 * tiene se borra de la caché. Pedir solo «lo nuevo» no bastaba: si una alerta desaparecía en el
 * servidor (base de datos restaurada o reiniciada), el navegador la conservaba para siempre.
 *
 * La instantánea y los mensajes en vivo viajan por canales distintos y pueden cruzarse, así que:
 *  - no se borra una alerta que llegó por WebSocket después de pedir la instantánea, y
 *  - no se sobrescribe una versión local más reciente que la de la instantánea.
 */
export async function syncAlerts(): Promise<void> {
  const requestedAt = Date.now()
  const snapshot = await api.alerts()
  const snapshotIds = new Set(snapshot.map((alert) => alert.id))

  await db.transaction('rw', db.alerts, async () => {
    const local = new Map((await db.alerts.toArray()).map((alert) => [alert.id, alert]))

    const gone = [...local.keys()].filter(
      (id) => !snapshotIds.has(id) && (liveAlertReceivedAt.get(id) ?? 0) < requestedAt,
    )
    await db.alerts.bulkDelete(gone)

    await db.alerts.bulkPut(
      snapshot.filter((alert) => {
        const current = local.get(alert.id)
        return !current || Date.parse(current.updatedAt) <= Date.parse(alert.updatedAt)
      }),
    )
  })

  // Lo recibido antes de esta descarga ya está cubierto por la instantánea.
  for (const [id, receivedAt] of liveAlertReceivedAt) {
    if (receivedAt < requestedAt) liveAlertReceivedAt.delete(id)
  }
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
      liveAlertReceivedAt.set(message.alert.id, Date.now())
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
