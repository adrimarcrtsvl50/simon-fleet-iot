const apiUrl = (import.meta.env.VITE_API_URL as string | undefined) ?? 'http://localhost:5080'

/** Quita las barras finales con un bucle: la expresión regular equivalente la marca Sonar (S5852). */
function withoutTrailingSlashes(url: string): string {
  let end = url.length
  while (end > 0 && url[end - 1] === '/') end--
  return url.slice(0, end)
}

export const API_URL = withoutTrailingSlashes(apiUrl)

/** http → ws y https → wss. */
export const WS_URL = `${API_URL.replace(/^http/, 'ws')}/ws`

export const MAP_STYLE_LIGHT = 'https://tiles.openfreemap.org/styles/positron'
export const MAP_STYLE_DARK = 'https://tiles.openfreemap.org/styles/dark'

/** Centro de Bogotá: vista inicial del mapa mientras no hay vehículos. */
export const MAP_INITIAL_CENTER: [number, number] = [-74.085, 4.665]
