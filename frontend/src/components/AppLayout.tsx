import { useLiveQuery } from 'dexie-react-hooks'
import { NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth/useAuth'
import { db } from '../db/fleetDb'
import { AlertToasts } from '../features/alerts/AlertToasts'
import { isUnattended, usePendingAcks } from '../lib/hooks'
import { connectionLevel, useConnection } from '../sync/connectionStore'
import { ConnectionBadge } from './ConnectionBadge'
import { OfflineIcon, TruckIcon } from './Icons'

/**
 * Marco de las páginas autenticadas: marca, navegación, estado de red y el hueco
 * (<Outlet />) donde React Router monta el panel o las alertas.
 */
export function AppLayout() {
  const { session, isAdmin, logout } = useAuth()
  const connection = useConnection()
  // Reconocimientos hechos sin red: cuentan como atendidos aunque el servidor aún no lo sepa.
  const pendingAcks = usePendingAcks()
  // useLiveQuery se vuelve a ejecutar solo cuando IndexedDB cambia (REST, WebSocket o la cola).
  const alerts = useLiveQuery(() => db.alerts.toArray(), [], [])
  const unattended = alerts.filter((alert) => isUnattended(alert, pendingAcks)).length

  return (
    <div className="app">
      <header className="topbar">
        <div className="brand">
          <TruckIcon size={22} />
          Simon Fleet
        </div>

        <nav className="nav" aria-label="Secciones">
          <NavLink to="/" end>
            Flota
          </NavLink>
          {/* El enlace solo existe para administradores; la ruta y la API también están protegidas. */}
          {isAdmin && (
            <NavLink to="/alertas">
              Alertas
              {unattended > 0 && (
                <span className="count" aria-label={`${unattended} sin reconocer`}>
                  {unattended}
                </span>
              )}
            </NavLink>
          )}
        </nav>

        <ConnectionBadge />

        <div className="topbar__user">
          <span>{session?.user.email}</span>
          <span className="role-chip">{isAdmin ? 'Admin' : 'Operador'}</span>
          <button type="button" className="button button--small" onClick={() => void logout()}>
            Cerrar sesión
          </button>
        </div>
      </header>

      {connectionLevel(connection) !== 'online' && (
        <div className="banner" role="status">
          <OfflineIcon size={18} />
          <span>
            Sin conexión con el servidor: estás viendo los datos guardados en este dispositivo.
            {isAdmin && ' Lo que hagas ahora se enviará automáticamente al reconectar.'}
          </span>
        </div>
      )}

      <main className="main">
        <Outlet />
      </main>

      {isAdmin && <AlertToasts />}
    </div>
  )
}
