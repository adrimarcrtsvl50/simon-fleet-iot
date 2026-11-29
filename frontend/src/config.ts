const apiUrl = (import.meta.env.VITE_API_URL as string | undefined) ?? 'http://localhost:5080'

export const API_URL = apiUrl.replace(/\/+$/, '')

/** http → ws y https → wss. */
export const WS_URL = `${API_URL.replace(/^http/, 'ws')}/ws`

export const MAP_STYLE_LIGHT = 'https://tiles.openfreemap.org/styles/positron'
export const MAP_STYLE_DARK = 'https://tiles.openfreemap.org/styles/dark'

/** Centro de Bogotá: vista inicial del mapa mientras no hay vehículos. */
export const MAP_INITIAL_CENTER: [number, number] = [-74.085, 4.665]
