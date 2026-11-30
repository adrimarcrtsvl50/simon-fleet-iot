import { useLiveQuery } from 'dexie-react-hooks'
import { useState } from 'react'
import { AlertStatePill, SeverityPill, type AlertState } from '../../components/StatusPill'
import { db } from '../../db/fleetDb'
import { formatDateTime } from '../../lib/format'
import { usePendingAcks } from '../../lib/hooks'
import { acknowledgeAlert } from '../../sync/outbox'
import type { Alert } from '../../types'

/**
 * Panel de alertas predictivas. Solo existe para administradores: la ruta está oculta para el resto
 * y, además, el servidor nunca les envía alertas ni por REST (403) ni por WebSocket.
 */
export function AlertsPage() {
  const [showResolved, setShowResolved] = useState(false)
  const alerts = useLiveQuery(() => db.alerts.orderBy('updatedAt').reverse().toArray(), [], [])
  const pendingAcks = usePendingAcks()

  const active = alerts.filter((alert) => !alert.resolvedAt)
  const visible = showResolved ? alerts : active

  return (
    <div className="page">
      <header className="page__header">
        <div>
          <h1>Alertas predictivas</h1>
          <p className="muted">
            Se generan cuando, al ritmo de consumo actual, a un vehículo le queda menos de una hora de autonomía.
          </p>
        </div>
        <label>
          <input type="checkbox" checked={showResolved} onChange={(event) => setShowResolved(event.target.checked)} />{' '}
          Mostrar resueltas
        </label>
      </header>

      {visible.length === 0 ? (
        <div className="empty">
          <p>No hay alertas {showResolved ? 'registradas' : 'activas'}.</p>
          <p className="muted">Toda la flota tiene más de una hora de autonomía.</p>
        </div>
      ) : (
        <ul className="alert-list">
          {visible.map((alert) => (
            <AlertCard key={alert.id} alert={alert} state={stateOf(alert, pendingAcks)} />
          ))}
        </ul>
      )}
    </div>
  )
}

function stateOf(alert: Alert, pendingAcks: Set<string>): AlertState {
  if (alert.resolvedAt) return 'resolved'
  if (alert.acknowledgedAt) return 'acknowledged'
  return pendingAcks.has(alert.id) ? 'pending' : 'active'
}

function AlertCard({ alert, state }: Readonly<{ alert: Alert; state: AlertState }>) {
  return (
    <li className="alert-card" data-severity={alert.severity} data-resolved={state === 'resolved'}>
      <div>
        <div className="alert-card__head">
          <SeverityPill severity={alert.severity} />
          <span className="alert-card__vehicle">{alert.vehicleName}</span>
          <span className="muted">{alert.plate}</span>
          <span className="mono muted">{alert.deviceId}</span>
        </div>
        <p className="alert-card__message">{alert.message}</p>
        <div className="alert-card__meta">
          <span>Detectada: {formatDateTime(alert.createdAt)}</span>
          {alert.resolvedAt && <span>Resuelta: {formatDateTime(alert.resolvedAt)}</span>}
          <AlertStatePill state={state} />
        </div>
      </div>

      {state === 'active' && (
        // Funciona también sin conexión: el reconocimiento queda en la cola y se envía al reconectar.
        <button type="button" className="button" onClick={() => void acknowledgeAlert(alert.id)}>
          Reconocer
        </button>
      )}
    </li>
  )
}
