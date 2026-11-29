import { AppState, PermissionsAndroid, Platform } from 'react-native'

/** Primera versión de Android (17) que exige un permiso propio para hablar con la red local. */
const FIRST_API_LEVEL_WITH_PERMISSION = 37

/** Margen para que el diálogo del sistema llegue a tapar la app; si no lo hace, no va a aparecer. */
const DIALOG_APPEARANCE_MS = 1_500

const IPV4 = /^\d{1,3}(\.\d{1,3}){3}$/
const PRIVATE_IPV4 = /^(10\.|192\.168\.|169\.254\.|172\.(1[6-9]|2\d|3[01])\.)/

/** ¿La URL apunta a un equipo de la red local (IPv4 privada o nombre `.local`)? */
export function isLocalNetworkUrl(url: string): boolean {
  const host = /^[a-z][a-z\d+.-]*:\/\/([^/:?#]+)/i.exec(url)?.[1]?.toLowerCase()
  if (!host) return false
  return host.endsWith('.local') || (IPV4.test(host) && PRIVATE_IPV4.test(host))
}

/**
 * Muestra el diálogo del sistema y espera a que el usuario lo cierre.
 *
 * No basta con esperar la promesa de `request`: en Expo Go la respuesta del diálogo no vuelve a
 * JavaScript y la promesa queda pendiente para siempre. Por eso también se da por cerrado cuando la
 * app regresa a primer plano, o si pasado un momento el diálogo ni siquiera llegó a taparla.
 */
async function showPermissionDialog(): Promise<void> {
  let covered = false
  let timer: ReturnType<typeof setTimeout> | undefined
  let stopListening = () => {}

  const dismissed = new Promise<void>((resolve) => {
    const subscription = AppState.addEventListener('change', (state) => {
      if (state !== 'active') covered = true
      else if (covered) resolve()
    })
    stopListening = () => subscription.remove()
    timer = setTimeout(() => {
      if (!covered) resolve()
    }, DIALOG_APPEARANCE_MS)
  })

  try {
    await Promise.race([PermissionsAndroid.request(PermissionsAndroid.PERMISSIONS.ACCESS_LOCAL_NETWORK), dismissed])
  } finally {
    clearTimeout(timer)
    stopListening()
  }
}

let alreadyAsked = false
let inFlight: Promise<boolean> | null = null

async function checkOrRequest(): Promise<boolean> {
  const permission = PermissionsAndroid.PERMISSIONS.ACCESS_LOCAL_NETWORK
  if (await PermissionsAndroid.check(permission)) return true

  // Se pregunta una sola vez por arranque: la sincronización reintenta sola y no debe insistir.
  if (alreadyAsked) return false
  alreadyAsked = true

  await showPermissionDialog()
  return PermissionsAndroid.check(permission)
}

/**
 * Desde Android 17 el permiso de internet ya no alcanza para conectarse a equipos de la red local:
 * hace falta que el usuario lo autorice aparte. Sin esa autorización la conexión no falla con un
 * error claro, simplemente nunca recibe respuesta.
 *
 * Devuelve `false` solo si el permiso hacía falta y no se concedió. Aun así conviene intentar la
 * petición: Android decide qué es «red local» según la red del dispositivo, y eso no se ve desde aquí.
 */
export function ensureLocalNetworkAccess(url: string): Promise<boolean> {
  const needsPermission =
    Platform.OS === 'android' && Number(Platform.Version) >= FIRST_API_LEVEL_WITH_PERMISSION && isLocalNetworkUrl(url)
  if (!needsPermission) return Promise.resolve(true)

  // Varias peticiones simultáneas comparten un único diálogo.
  inFlight ??= checkOrRequest()
    .catch(() => false)
    .finally(() => {
      inFlight = null
    })
  return inFlight
}
