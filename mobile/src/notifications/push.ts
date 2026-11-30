import Constants from 'expo-constants'
import * as Device from 'expo-device'
import * as Notifications from 'expo-notifications'
import { Platform } from 'react-native'
import { api } from '../api/client'
import type { Alert } from '../types'

const ALERTS_CHANNEL = 'alerts'

/** Token Expo registrado en el servidor, si lo hay. Mientras exista, el push lo envía el backend. */
let registeredToken: string | null = null

// Con la app abierta, las notificaciones también se muestran (por defecto iOS las oculta).
Notifications.setNotificationHandler({
  handleNotification: async () => ({
    shouldShowBanner: true,
    shouldShowList: true,
    shouldPlaySound: true,
    shouldSetBadge: false,
  }),
})

/**
 * Pide permiso y registra el dispositivo para recibir alertas.
 *
 * Hay dos caminos, y la app usa el mejor disponible:
 *  - **Push remoto**: el backend envía la alerta a través de Expo aunque la app esté cerrada.
 *    Requiere un dispositivo físico y un *development build* con un proyecto EAS.
 *  - **Notificación local** (respaldo): si no se pudo registrar, la app genera la notificación ella
 *    misma al recibir la alerta por WebSocket. Funciona en Expo Go, pero solo con la app en marcha.
 */
export async function registerForPush(): Promise<void> {
  if (Platform.OS === 'android') {
    await Notifications.setNotificationChannelAsync(ALERTS_CHANNEL, {
      name: 'Alertas de combustible',
      importance: Notifications.AndroidImportance.HIGH,
    })
  }

  const current = await Notifications.getPermissionsAsync()
  const permission = current.granted ? current : await Notifications.requestPermissionsAsync()
  if (!permission.granted) return

  const projectId = Constants.expoConfig?.extra?.eas?.projectId as string | undefined
  if (!Device.isDevice || !projectId) return

  try {
    const { data: token } = await Notifications.getExpoPushTokenAsync({ projectId })
    await api.registerPushToken(token)
    registeredToken = token
  } catch {
    // Sin token remoto se sigue con notificaciones locales.
  }
}

export async function unregisterPush(): Promise<void> {
  if (!registeredToken) return
  await api.unregisterPushToken(registeredToken).catch(() => {})
  registeredToken = null
}

/** Notificación local de una alerta recibida en vivo. No hace nada si ya llega por push remoto. */
export async function notifyAlertLocally(alert: Alert): Promise<void> {
  if (registeredToken) return

  await Notifications.scheduleNotificationAsync({
    content: {
      title: `${alert.severity === 'critical' ? 'Combustible crítico' : 'Combustible bajo'}: ${alert.vehicleName}`,
      body: `${alert.plate} · ${alert.message}`,
      data: { alertId: alert.id, vehicleId: alert.vehicleId },
      sound: 'default',
    },
    trigger: Platform.OS === 'android' ? { channelId: ALERTS_CHANNEL } : null,
  })
}
