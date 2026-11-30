import { Link } from 'react-router'
import { CloseIcon } from '../../components/Icons'
import { SeverityPill } from '../../components/StatusPill'
import { toastStore, useToasts } from '../../sync/toastStore'

/** Avisos emergentes de las alertas que llegan en vivo por WebSocket. */
export function AlertToasts() {
  const toasts = useToasts()
  if (toasts.length === 0) return null

  return (
    <div className="toasts" role="status" aria-live="polite">
      {toasts.map((alert) => (
        <div key={alert.id} className="toast" data-severity={alert.severity}>
          <div className="toast__head">
            <SeverityPill severity={alert.severity} />
            <button
              type="button"
              className="button button--ghost button--small"
              aria-label="Cerrar aviso"
              onClick={() => toastStore.dismiss(alert.id)}
            >
              <CloseIcon />
            </button>
          </div>
          <p className="toast__body">
            <strong>{alert.vehicleName}</strong> ({alert.plate}). {alert.message}
          </p>
          <div className="toast__actions">
            <Link className="button button--small" to="/alertas" onClick={() => toastStore.dismiss(alert.id)}>
              Ver alertas
            </Link>
          </div>
        </div>
      ))}
    </div>
  )
}
