import NetInfo from '@react-native-community/netinfo'
import { useEffect, type ReactNode } from 'react'
import { AppState } from 'react-native'
import { useAuth } from '../auth/AuthProvider'
import { WS_URL } from '../config'
import { notifyAlertLocally, registerForPush } from '../notifications/push'
import { fleetStore } from '../store/fleetStore'
import { applyServerMessage, syncAll } from './fleetSync'
import { RealtimeClient } from './realtime'

/**
 * Mantiene el almacén local al día mientras haya sesión. No pinta nada: solo coordina.
 *
 *  - Al entrar y en cada (re)conexión del WebSocket → puesta al día completa (`syncAll`).
 *  - Mensajes en vivo → se escriben en el almacén y las pantallas se actualizan solas.
 *  - NetInfo avisa de cortes de red; AppState, de que la app vuelve a primer plano.
 */
export function SyncProvider({ children }: { children: ReactNode }) {
  const { session, isAdmin, expireSession } = useAuth()
  const token = session?.accessToken

  useEffect(() => {
    if (!token) return

    // Un fallo de red se ignora a propósito: la interfaz ya está mostrando lo guardado.
    const catchUp = () => void syncAll(isAdmin).catch(() => {})

    const realtime = new RealtimeClient(WS_URL, {
      getToken: () => token,
      onStatus: (status) => fleetStore.set({ realtime: status }),
      onReady: catchUp,
      onUnauthorized: expireSession,
      onMessage: (message) => {
        applyServerMessage(message)
        const isNewRisk =
          message.type === 'alert' && !message.alert.resolvedAt && !message.alert.acknowledgedAt
        if (isNewRisk) void notifyAlertLocally(message.alert).catch(() => {})
      },
    })

    const stopNetInfo = NetInfo.addEventListener((network) => {
      const online = network.isConnected !== false
      if (online === fleetStore.get().online) return

      fleetStore.set({ online })
      if (online) realtime.reconnectNow()
      else realtime.suspend()
    })

    // El sistema congela la app en segundo plano y el socket muere: al volver se reconecta ya.
    const appState = AppState.addEventListener('change', (next) => {
      if (next === 'active') realtime.reconnectNow()
    })

    if (isAdmin) void registerForPush().catch(() => {})
    catchUp()
    realtime.start()

    return () => {
      stopNetInfo()
      appState.remove()
      realtime.stop()
    }
  }, [token, isAdmin, expireSession])

  return children
}
