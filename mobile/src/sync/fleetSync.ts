import { api, ApiError } from '../api/client'
import { fleetStore, mergeTelemetry } from '../store/fleetStore'
import type { Alert, Reading, ServerMessage, TelemetryPoint, Vehicle } from '../types'

const HISTORY_MAX_POINTS = 200
const PREFETCH_RANGE_MS = 60 * 60 * 1000
const PREFETCH_MAX_VEHICLES = 20

function toPoint(vehicleId: string, reading: Reading): TelemetryPoint {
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

/** Añade a la caché la última lectura de cada vehículo recibido. */
function withLatestReadings(
  telemetry: Record<string, TelemetryPoint[]>,
  vehicles: Vehicle[],
): Record<string, TelemetryPoint[]> {
  const next = { ...telemetry }
  for (const vehicle of vehicles) {
    if (vehicle.lastReading) {
      next[vehicle.id] = mergeTelemetry(next[vehicle.id], [toPoint(vehicle.id, vehicle.lastReading)])
    }
  }
  return next
}

/** Reemplaza la flota local por la del servidor, incluida la telemetría de vehículos que ya no existen. */
export async function syncVehicles(): Promise<void> {
  const vehicles = await api.vehicles()
  const currentIds = new Set(vehicles.map((vehicle) => vehicle.id))

  fleetStore.set((current) => {
    const known = Object.fromEntries(
      Object.entries(current.telemetry).filter(([vehicleId]) => currentIds.has(vehicleId)),
    )
    return {
      vehicles: Object.fromEntries(vehicles.map((vehicle) => [vehicle.id, vehicle])),
      telemetry: withLatestReadings(known, vehicles),
      lastSyncAt: Date.now(),
    }
  })
}

/** Momento (reloj local) en que llegó en vivo cada alerta; solo importa mientras hay una descarga en curso. */
const liveAlertReceivedAt = new Map<string, number>()

/**
 * Reconcilia las alertas locales con una **instantánea** del servidor: lo que el servidor ya no
 * tiene se borra de la caché. Pedir solo «lo nuevo» no bastaba: si una alerta desaparecía en el
 * servidor (base de datos restaurada o reiniciada), el teléfono la conservaba para siempre.
 *
 * La instantánea y los mensajes en vivo pueden cruzarse, así que no se borra una alerta que llegó
 * por WebSocket después de pedirla, ni se sobrescribe una versión local más reciente.
 */
export async function syncAlerts(): Promise<void> {
  const requestedAt = Date.now()
  const snapshot = await api.alerts()

  fleetStore.set((current) => {
    const next: Record<string, Alert> = {}

    for (const alert of snapshot) {
      const local = current.alerts[alert.id]
      const localIsNewer = local && Date.parse(local.updatedAt) > Date.parse(alert.updatedAt)
      next[alert.id] = localIsNewer ? local : alert
    }
    for (const [id, alert] of Object.entries(current.alerts)) {
      if (!(id in next) && (liveAlertReceivedAt.get(id) ?? 0) >= requestedAt) next[id] = alert
    }

    return { alerts: next }
  })

  // Lo recibido antes de esta descarga ya está cubierto por la instantánea.
  for (const [id, receivedAt] of liveAlertReceivedAt) {
    if (receivedAt < requestedAt) liveAlertReceivedAt.delete(id)
  }
}

export async function syncHistory(vehicleId: string, rangeMs: number): Promise<void> {
  const to = new Date()
  const readings = await api.history(vehicleId, new Date(to.getTime() - rangeMs), to, HISTORY_MAX_POINTS)
  const points = readings.map((reading) => toPoint(vehicleId, reading))

  fleetStore.set((current) => ({
    telemetry: { ...current.telemetry, [vehicleId]: mergeTelemetry(current.telemetry[vehicleId], points) },
  }))
}

/**
 * Puesta al día completa, al entrar y cada vez que vuelve la conexión: primero sube lo que se hizo
 * sin red y después baja el estado actual, incluida la última hora de cada vehículo para que sus
 * gráficos se puedan ver sin conexión.
 */
export async function syncAll(isAdmin: boolean): Promise<void> {
  if (isAdmin) await flushOutbox()
  await syncVehicles()
  if (isAdmin) await syncAlerts()

  const vehicleIds = Object.keys(fleetStore.get().vehicles).slice(0, PREFETCH_MAX_VEHICLES)
  for (const vehicleId of vehicleIds) {
    await syncHistory(vehicleId, PREFETCH_RANGE_MS).catch(() => {})
  }
}

/** Aplica al almacén local un mensaje recibido en vivo por WebSocket. */
export function applyServerMessage(message: ServerMessage): void {
  if (message.type === 'vehicle') {
    const { vehicle } = message
    fleetStore.set((current) => ({
      vehicles: { ...current.vehicles, [vehicle.id]: vehicle },
      telemetry: withLatestReadings(current.telemetry, [vehicle]),
      lastSyncAt: Date.now(),
    }))
  } else if (message.type === 'alert') {
    const { alert } = message
    liveAlertReceivedAt.set(alert.id, Date.now())
    fleetStore.set((current) => ({ alerts: { ...current.alerts, [alert.id]: alert } }))
  }
}

// ---------- Cola de salida (acciones hechas sin conexión) ----------

let flushInProgress: Promise<void> | null = null

/** Reconoce una alerta. Sin conexión queda en cola y se envía sola al reconectar. */
export async function acknowledgeAlert(alertId: string): Promise<void> {
  fleetStore.set((current) =>
    current.outbox.some((item) => item.alertId === alertId)
      ? {}
      : {
          outbox: [
            ...current.outbox,
            { kind: 'ackAlert', alertId, createdAt: new Date().toISOString(), attempts: 0 },
          ],
        },
  )
  // La acción no debe perderse aunque la app se cierre justo después.
  await fleetStore.flush()
  await flushOutbox()
}

export function flushOutbox(): Promise<void> {
  flushInProgress ??= sendPending().finally(() => {
    flushInProgress = null
  })
  return flushInProgress
}

async function sendPending(): Promise<void> {
  // La cola nunca se modifica en sitio (cada cambio crea un arreglo nuevo), así que se puede recorrer tal cual.
  for (const item of fleetStore.get().outbox) {
    let acknowledged: Alert | null = null
    try {
      acknowledged = await api.acknowledgeAlert(item.alertId)
    } catch (error) {
      const permanent = error instanceof ApiError && !error.isTransient && error.status !== 401
      if (!permanent) {
        // Sin red o servidor caído: se conserva y se reintenta en la próxima reconexión, en orden.
        fleetStore.set((current) => ({
          outbox: current.outbox.map((queued) =>
            queued.alertId === item.alertId ? { ...queued, attempts: queued.attempts + 1 } : queued,
          ),
        }))
        return
      }
      // El servidor nunca la aceptará (la alerta ya no existe): se descarta para no bloquear la cola.
    }

    const saved = acknowledged
    fleetStore.set((current) => ({
      outbox: current.outbox.filter((queued) => queued.alertId !== item.alertId),
      alerts: saved ? { ...current.alerts, [saved.id]: saved } : current.alerts,
    }))
  }
}
