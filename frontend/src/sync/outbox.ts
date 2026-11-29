import { api, ApiError } from '../api/client'
import { db } from '../db/fleetDb'

/**
 * Cola de salida (patrón «outbox»): toda acción del usuario se guarda primero en IndexedDB y después
 * se intenta enviar. Si no hay conexión se queda en la cola y se reenvía, en orden, al reconectar.
 * El servidor trata el reconocimiento como idempotente, así que repetir un envío nunca hace daño.
 */

let flushInProgress: Promise<void> | null = null

/** Reconoce una alerta. Funciona sin conexión: queda pendiente y se envía cuando se pueda. */
export async function acknowledgeAlert(alertId: string): Promise<void> {
  const alreadyQueued = await db.outbox.where('alertId').equals(alertId).count()
  if (alreadyQueued === 0) {
    await db.outbox.add({ kind: 'ackAlert', alertId, createdAt: new Date().toISOString(), attempts: 0 })
  }

  await flushOutbox()
}

/** Envía lo pendiente. Las llamadas simultáneas comparten una sola ejecución. */
export function flushOutbox(): Promise<void> {
  flushInProgress ??= sendPending().finally(() => {
    flushInProgress = null
  })
  return flushInProgress
}

async function sendPending(): Promise<void> {
  const pending = await db.outbox.orderBy(':id').toArray()

  for (const item of pending) {
    try {
      const alert = await api.acknowledgeAlert(item.alertId)
      await db.transaction('rw', [db.alerts, db.outbox], async () => {
        await db.alerts.put(alert)
        await db.outbox.delete(item.id)
      })
    } catch (error) {
      if (isPermanentFailure(error)) {
        // El servidor nunca la aceptará (p. ej. la alerta ya no existe): se descarta para no bloquear la cola.
        await db.outbox.delete(item.id)
        continue
      }

      // Sin red o servidor caído: se conserva y se deja de intentar hasta la próxima reconexión,
      // respetando el orden de las acciones.
      await db.outbox.update(item.id, { attempts: item.attempts + 1 })
      return
    }
  }
}

function isPermanentFailure(error: unknown): boolean {
  // Un 401 no es permanente: tras volver a iniciar sesión el envío funcionará.
  return error instanceof ApiError && !error.isTransient && error.status !== 401
}
