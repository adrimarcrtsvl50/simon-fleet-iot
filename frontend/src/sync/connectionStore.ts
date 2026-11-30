import { useSyncExternalStore } from 'react'

export type RealtimeStatus = 'idle' | 'connecting' | 'open' | 'closed'

export interface ConnectionState {
  /** Lo que informa el navegador. Puede decir «en línea» aunque el servidor no responda. */
  online: boolean
  /** Estado real del canal con el servidor. */
  realtime: RealtimeStatus
  /** Última vez que se recibieron datos frescos (ms), o `null` si nunca. */
  lastSyncAt: number | null
}

export type ConnectionLevel = 'online' | 'reconnecting' | 'offline'

type Listener = () => void

let state: ConnectionState = {
  online: typeof navigator === 'undefined' ? true : navigator.onLine,
  realtime: 'idle',
  lastSyncAt: null,
}
const listeners = new Set<Listener>()

/** Pequeño almacén observable: el estado de conexión lo consultan varios componentes sin relación entre sí. */
export const connectionStore = {
  get: (): ConnectionState => state,

  set(patch: Partial<ConnectionState>): void {
    const next = { ...state, ...patch }
    const changed = (Object.keys(next) as (keyof ConnectionState)[]).some((key) => next[key] !== state[key])
    if (!changed) return

    state = next
    listeners.forEach((listener) => listener())
  },

  subscribe(listener: Listener): () => void {
    listeners.add(listener)
    return () => listeners.delete(listener)
  },
}

export function connectionLevel(current: ConnectionState): ConnectionLevel {
  if (!current.online) return 'offline'
  return current.realtime === 'open' ? 'online' : 'reconnecting'
}

export function useConnection(): ConnectionState {
  return useSyncExternalStore(connectionStore.subscribe, connectionStore.get)
}
