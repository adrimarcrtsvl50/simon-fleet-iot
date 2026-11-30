import type { ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router'
import type { Role } from '../types'
import { useAuth } from './useAuth'

/** Sin sesión va al login y, al entrar, vuelve a la ruta que pedía. */
export function RequireAuth({ children }: Readonly<{ children: ReactNode }>) {
  const { session } = useAuth()
  const location = useLocation()
  if (!session) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  return <>{children}</>
}

/** Oculta la ruta a otro rol. La protección real es el 403 del servidor. */
export function RequireRole({ role, children }: Readonly<{ role: Role; children: ReactNode }>) {
  const { session } = useAuth()
  if (session?.user.role !== role) return <Navigate to="/" replace />
  return <>{children}</>
}
