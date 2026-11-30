import { useLiveQuery } from 'dexie-react-hooks'
import { useEffect, useState } from 'react'
import { db } from '../db/fleetDb'
import type { Alert } from '../types'

/** Hora actual que se refresca sola; sirve para textos como «hace 12 s». */
export function useNow(intervalMs: number): number {
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), intervalMs)
    return () => clearInterval(timer)
  }, [intervalMs])

  return now
}

/** Acciones hechas sin conexión que aún no se han enviado. */
export function usePendingCount(): number {
  return useLiveQuery(() => db.outbox.count(), [], 0)
}

/** IDs de las alertas cuyo reconocimiento está en la cola de salida. */
export function usePendingAcks(): Set<string> {
  const pending = useLiveQuery(() => db.outbox.toArray(), [], [])
  return new Set(pending.map((item) => item.alertId))
}

/** Alertas que piden atención: ni resueltas ni reconocidas (tampoco localmente). */
export function isUnattended(alert: Alert, pendingAcks: Set<string>): boolean {
  return !alert.resolvedAt && !alert.acknowledgedAt && !pendingAcks.has(alert.id)
}
