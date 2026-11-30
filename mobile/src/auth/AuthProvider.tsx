import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, setUnauthorizedHandler } from '../api/client'
import { unregisterPush } from '../notifications/push'
import { fleetStore } from '../store/fleetStore'
import type { Session } from '../types'
import { sessionStore } from './session'

interface AuthContextValue {
  /** `false` mientras se leen del dispositivo la sesión y la caché guardadas. */
  ready: boolean
  session: Session | null
  isAdmin: boolean
  sessionExpired: boolean
  login: (email: string, password: string) => Promise<void>
  logout: () => Promise<void>
  expireSession: () => void
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: Readonly<{ children: ReactNode }>) {
  const [ready, setReady] = useState(false)
  const [session, setSession] = useState<Session | null>(null)
  const [sessionExpired, setSessionExpired] = useState(false)

  // El servidor rechazó el token: se cierra la sesión pero se conservan los datos y la cola local.
  const expireSession = useCallback(() => {
    if (!sessionStore.get()) return
    void sessionStore.clear()
    setSession(null)
    setSessionExpired(true)
  }, [])

  useEffect(() => {
    setUnauthorizedHandler(expireSession)
    void Promise.all([sessionStore.load(), fleetStore.hydrate()]).then(([stored]) => {
      setSession(stored)
      setReady(true)
    })
  }, [expireSession])

  const login = useCallback(async (email: string, password: string) => {
    const next = await api.login(email, password)

    // La caché pertenece a un usuario: si entra otro distinto se borra, para que un operador
    // nunca herede lo que dejó guardado un administrador.
    if (fleetStore.get().ownerUserId !== next.user.id) await fleetStore.clear()
    fleetStore.set({ ownerUserId: next.user.id })

    await sessionStore.save(next)
    setSessionExpired(false)
    setSession(next)
  }, [])

  const logout = useCallback(async () => {
    await unregisterPush()
    await sessionStore.clear()
    setSession(null)
    setSessionExpired(false)
    await fleetStore.clear()
  }, [])

  const value = useMemo<AuthContextValue>(
    () => ({
      ready,
      session,
      isAdmin: session?.user.role === 'admin',
      sessionExpired,
      login,
      logout,
      expireSession,
    }),
    [ready, session, sessionExpired, login, logout, expireSession],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth debe usarse dentro de <AuthProvider>.')
  return context
}
