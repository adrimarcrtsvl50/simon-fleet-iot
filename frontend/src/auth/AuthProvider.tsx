import { useCallback, useLayoutEffect, useMemo, useState, type ReactNode } from 'react'
import { api, setUnauthorizedHandler } from '../api/client'
import { clearLocalData, getMeta, META, setMeta } from '../db/fleetDb'
import type { Session } from '../types'
import { clearSession, isExpired, loadSession, saveSession } from './session'
import { AuthContext, type AuthContextValue } from './useAuth'

/**
 * Con conexión, una sesión caducada se descarta al arrancar. Sin conexión se conserva: el usuario
 * puede seguir consultando lo guardado y el servidor decidirá cuando vuelva la red.
 */
function initialSession(): Session | null {
  const stored = loadSession()
  if (stored && isExpired(stored) && navigator.onLine) {
    clearSession()
    return null
  }
  return stored
}

export function AuthProvider({ children }: Readonly<{ children: ReactNode }>) {
  const [session, setSession] = useState<Session | null>(initialSession)
  const [sessionExpired, setSessionExpired] = useState(false)

  const expireSession = useCallback(() => {
    if (!loadSession()) return
    clearSession()
    setSession(null)
    setSessionExpired(true)
  }, [])

  // Efecto de layout: queda registrado antes de que cualquier componente hijo lance peticiones.
  useLayoutEffect(() => {
    setUnauthorizedHandler(expireSession)
    return () => setUnauthorizedHandler(() => {})
  }, [expireSession])

  const login = useCallback(async (email: string, password: string) => {
    const next = await api.login(email, password)

    // Los datos guardados pertenecen a un usuario concreto: si entra otro distinto se borran, para que
    // un operador nunca herede lo que dejó en caché un administrador (IDs completos, alertas).
    const owner = await getMeta<string>(META.ownerUserId)
    if (owner !== next.user.id) await clearLocalData()
    await setMeta(META.ownerUserId, next.user.id)

    saveSession(next)
    setSessionExpired(false)
    setSession(next)
  }, [])

  const logout = useCallback(async () => {
    clearSession()
    setSession(null)
    setSessionExpired(false)
    await clearLocalData()
  }, [])

  const value = useMemo<AuthContextValue>(
    () => ({ session, isAdmin: session?.user.role === 'admin', sessionExpired, login, logout, expireSession }),
    [session, sessionExpired, login, logout, expireSession],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
