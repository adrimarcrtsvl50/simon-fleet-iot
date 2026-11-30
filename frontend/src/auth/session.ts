import type { Session } from '../types'

const STORAGE_KEY = 'simonfleet.session'

/**
 * Se guarda en localStorage para abrir la app sin conexión. Un XSS podría leer el token;
 * se mitiga con vida corta, sin HTML inyectado y con el servidor como autoridad de los permisos.
 */
export function loadSession(): Session | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (!raw) return null

    const session = JSON.parse(raw) as Partial<Session>
    const valid = typeof session.accessToken === 'string'
      && typeof session.expiresAt === 'string'
      && typeof session.user?.id === 'string'
      && (session.user.role === 'admin' || session.user.role === 'user')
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
