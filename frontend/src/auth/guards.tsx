import type { ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router'
import type { Role } from '../types'
import { useAuth } from './useAuth'

/** Solo deja pasar a usuarios con sesión; el resto va al login y vuelve después a donde iba. */
export function RequireAuth({ children }: Readonly<{ children: ReactNode }>) {
  const { session } = useAuth()
  const location = useLocation()

  if (!session) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  return <>{children}</>
}

/**
 * Oculta una ruta a quien no tenga el rol indicado. Es solo comodidad de interfaz: la protección
 * real está en el servidor, que responde 403 y nunca envía esos datos a otros roles.
 */
export function RequireRole({ role, children }: Readonly<{ role: Role; children: ReactNode }>) {
  const { session } = useAuth()

  if (session?.user.role !== role) return <Navigate to="/" replace />
  return <>{children}</>
}
