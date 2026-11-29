import { formatAgo } from '../lib/format'
import { useNow, usePendingCount } from '../lib/hooks'
import { connectionLevel, useConnection, type ConnectionLevel } from '../sync/connectionStore'

const LABEL: Record<ConnectionLevel, string> = {
  online: 'En línea',
  reconnecting: 'Reconectando…',
  offline: 'Sin conexión',
}

/** Estado de la conexión, antigüedad de los datos y cambios locales aún sin enviar. */
export function ConnectionBadge() {
  const connection = useConnection()
  const pending = usePendingCount()
  const now = useNow(5_000)
  const level = connectionLevel(connection)

  const details = [
    connection.lastSyncAt ? `Datos de ${formatAgo(connection.lastSyncAt, now)}` : 'Sin datos todavía',
    pending > 0 ? `${pending} ${pending === 1 ? 'cambio pendiente' : 'cambios pendientes'}` : null,
  ].filter(Boolean)

  return (
    <div className="connection" data-level={level} role="status">
      <span className="connection__dot" aria-hidden="true" />
      <span className="connection__label">{LABEL[level]}</span>
      <span className="muted">{details.join(' · ')}</span>
    </div>
  )
}
