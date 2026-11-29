import { createContext, useContext } from 'react'
import type { Session } from '../types'

export interface AuthContextValue {
  session: Session | null
  isAdmin: boolean
  /** `true` si la última sesión terminó porque el servidor rechazó el token. */
  sessionExpired: boolean
  login: (email: string, password: string) => Promise<void>
  logout: () => Promise<void>
  /** El servidor rechazó el token: se cierra la sesión pero se conservan los datos locales. */
  expireSession: () => void
}

export const AuthContext = createContext<AuthContextValue | null>(null)

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth debe usarse dentro de <AuthProvider>.')
  return context
}
