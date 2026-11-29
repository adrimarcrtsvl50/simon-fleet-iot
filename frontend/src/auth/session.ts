import type { Session } from '../types'

const STORAGE_KEY = 'simonfleet.session'

/**
 * La sesión se guarda en localStorage para que la aplicación pueda abrirse sin conexión.
 * Trade-off asumido (ver DESIGN.md): un XSS podría leer el token; se mitiga con tokens de vida
 * corta, sin HTML inyectado y con el servidor como única autoridad sobre los permisos.
 */
export function loadSession(): Session | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (!raw) return null

    const session = JSON.parse(raw) as Partial<Session>
    const valid =
      typeof session.accessToken === 'string' &&
      typeof session.expiresAt === 'string' &&
      typeof session.user?.id === 'string' &&
      (session.user.role === 'admin' || session.user.role === 'user')

    return valid ? (session as Session) : null
  } catch {
    return null
  }
}

export function saveSession(session: Session): void {
  localStorage.setItem(STORAGE_KEY, JSON.stringify(session))
}

export function clearSession(): void {
  localStorage.removeItem(STORAGE_KEY)
}

export function isExpired(session: Session, now: number = Date.now()): boolean {
  return new Date(session.expiresAt).getTime() <= now
}
