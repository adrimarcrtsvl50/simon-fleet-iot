import { useEffect, type ReactNode } from 'react'
import { useAuth } from '../auth/useAuth'
import { WS_URL } from '../config'
import { connectionStore } from './connectionStore'
import { applyServerMessage, restoreLastSync, syncAll } from './fleetSync'
import { RealtimeClient } from './realtime'
import { toastStore } from './toastStore'

const FALLBACK_SYNC_INTERVAL_MS = 60_000

/**
 * Mantiene la base local al día mientras haya sesión. No pinta nada: solo coordina.
 *
 *  - Al entrar y cada vez que el WebSocket se (re)conecta → puesta al día completa (`syncAll`).
 *  - Mensajes en vivo → se escriben en IndexedDB y la interfaz se actualiza sola.
 *  - Eventos online/offline del navegador → suspenden o adelantan la reconexión.
 */
export function SyncProvider({ children }: { children: ReactNode }) {
  const { session, isAdmin, expireSession } = useAuth()
  const token = session?.accessToken

  useEffect(() => {
    if (!token) return

    // Cualquier fallo de red se ignora a propósito: la interfaz ya está mostrando lo guardado.
    const catchUp = () => void syncAll(isAdmin).catch(() => {})

    const realtime = new RealtimeClient(WS_URL, {
      getToken: () => token,
      onStatus: (status) => connectionStore.set({ realtime: status }),
      onReady: catchUp,
      onUnauthorized: expireSession,
      onMessage: (message) => {
        void applyServerMessage(message)
        const isNewRisk =
          message.type === 'alert' && !message.alert.resolvedAt && !message.alert.acknowledgedAt
        if (isNewRisk) toastStore.push(message.alert)
      },
    })

    const handleOnline = () => {
      connectionStore.set({ online: true })
      realtime.reconnectNow()
    }
    const handleOffline = () => {
      connectionStore.set({ online: false })
      realtime.suspend()
    }

    void restoreLastSync()
    connectionStore.set({ online: navigator.onLine })
    window.addEventListener('online', handleOnline)
    window.addEventListener('offline', handleOffline)

    catchUp()
    realtime.start()

    // Red de seguridad por si el WebSocket está bloqueado (proxy, cortafuegos): refresco periódico por REST.
    const fallback = setInterval(() => {
      if (navigator.onLine && connectionStore.get().realtime !== 'open') catchUp()
    }, FALLBACK_SYNC_INTERVAL_MS)

    return () => {
      clearInterval(fallback)
      window.removeEventListener('online', handleOnline)
      window.removeEventListener('offline', handleOffline)
      realtime.stop()
      toastStore.clear()
    }
  }, [token, isAdmin, expireSession])

  return children
}
