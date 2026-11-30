import Constants from 'expo-constants'

const API_PORT = 5080

/**
 * Dirección de la API. Un teléfono no puede usar `localhost` (apuntaría a sí mismo), así que:
 *  1. si existe `EXPO_PUBLIC_API_URL`, manda esa;
 *  2. si no, se usa la IP del equipo que sirve la app en desarrollo, que Expo ya conoce.
 */
function withoutTrailingSlashes(url: string): string {
  let end = url.length
  while (end > 0 && url[end - 1] === '/') end--
  return url.slice(0, end)
}

function resolveApiUrl(): string {
  const configured = process.env.EXPO_PUBLIC_API_URL
  if (configured) return withoutTrailingSlashes(configured)

  const devHost = Constants.expoConfig?.hostUri?.split(':')[0]
  return `http://${devHost ?? 'localhost'}:${API_PORT}`
}

export const API_URL = resolveApiUrl()
export const WS_URL = `${API_URL.replace(/^http/, 'ws')}/ws`

/** Centro de Bogotá: vista inicial del mapa. */
export const MAP_INITIAL_REGION = {
  latitude: 4.665,
  longitude: -74.085,
  latitudeDelta: 0.22,
  longitudeDelta: 0.22,
}

export const colors = {
  page: '#f4f4f1',
  surface: '#fcfcfb',
  surface2: '#f0efec',
  text: '#0b0b0b',
  text2: '#52514e',
  muted: '#7a7873',
  hairline: '#e1e0d9',
  accent: '#2a78d6',
  accentWash: '#e3eefc',
  seriesSpeed: '#2a78d6',
  seriesFuel: '#eb6834',
  good: '#0ca30c',
  warning: '#fab219',
  warningWash: '#fdf1d3',
  critical: '#d03b3b',
  criticalWash: '#f9dede',
} as const
