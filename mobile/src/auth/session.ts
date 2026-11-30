import * as SecureStore from 'expo-secure-store'
import type { Session } from '../types'

const STORAGE_KEY = 'simonfleet.session'

let current: Session | null = null

/**
 * La sesión se guarda en el almacén seguro del sistema (Keychain en iOS, Keystore en Android),
 * cifrada y fuera del alcance de otras apps. Se mantiene una copia en memoria para que cada
 * petición pueda leer el token de forma síncrona.
 */
export const sessionStore = {
  get: (): Session | null => current,

  async load(): Promise<Session | null> {
    try {
      const raw = await SecureStore.getItemAsync(STORAGE_KEY)
      const session = raw ? (JSON.parse(raw) as Session) : null
      current = session?.accessToken && session.user?.id ? session : null
    } catch {
      current = null
    }
    return current
  },

  async save(session: Session): Promise<void> {
    current = session
    await SecureStore.setItemAsync(STORAGE_KEY, JSON.stringify(session))
  },

  async clear(): Promise<void> {
    current = null
    await SecureStore.deleteItemAsync(STORAGE_KEY)
  },
}
