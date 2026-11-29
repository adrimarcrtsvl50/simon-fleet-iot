import { loadSession } from '../auth/session'
import { API_URL } from '../config'
import type { Alert, Reading, Session, Vehicle } from '../types'

/** El servidor respondió con un error (4xx / 5xx). */
export class ApiError extends Error {
  readonly status: number

  constructor(status: number, message: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }

  /** Reintentar más tarde puede funcionar (caída del servidor, límite de peticiones). */
  get isTransient(): boolean {
    return this.status >= 500 || this.status === 408 || this.status === 429
  }
}

/** No se pudo hablar con el servidor: sin red, servidor caído o tiempo de espera agotado. */
export class NetworkError extends Error {
  constructor(cause?: unknown) {
    super('No hay conexión con el servidor.', { cause })
    this.name = 'NetworkError'
  }
}

const REQUEST_TIMEOUT_MS = 10_000

let onUnauthorized: () => void = () => {}

/** La capa de sesión se suscribe aquí para enterarse de que el servidor rechazó el token. */
export function setUnauthorizedHandler(handler: () => void): void {
  onUnauthorized = handler
}

interface RequestOptions {
  method?: 'GET' | 'POST'
  body?: unknown
  /** `false` para peticiones públicas como el login. */
  authenticated?: boolean
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = 'GET', body, authenticated = true } = options
  const headers: Record<string, string> = { accept: 'application/json' }
  if (body !== undefined) headers['content-type'] = 'application/json'

  // El token se lee del almacén de sesión en cada petición (no de un estado de React), así nunca
  // sale una petición sin él por un problema de orden de inicialización.
  const token = authenticated ? (loadSession()?.accessToken ?? null) : null
  if (token) headers.authorization = `Bearer ${token}`

  let response: Response
  try {
    response = await fetch(`${API_URL}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
    })
  } catch (cause) {
    throw new NetworkError(cause)
  }

  // Solo cuenta como sesión caducada si el token rechazado sigue siendo el vigente: una respuesta
  // tardía de una sesión anterior no debe cerrar la actual.
  if (response.status === 401 && token && token === loadSession()?.accessToken) onUnauthorized()
  if (!response.ok) throw new ApiError(response.status, await readProblem(response))

  return response.status === 204 ? (undefined as T) : ((await response.json()) as T)
}

/** Extrae el mensaje de una respuesta de error en formato ProblemDetails. */
async function readProblem(response: Response): Promise<string> {
  try {
    const problem = (await response.json()) as { title?: string; detail?: string }
    return problem.detail ?? problem.title ?? `Error ${response.status}`
  } catch {
    return `Error ${response.status}`
  }
}

export const api = {
  login: (email: string, password: string) =>
    request<Session>('/api/auth/login', { method: 'POST', body: { email, password }, authenticated: false }),

  vehicles: () => request<Vehicle[]>('/api/vehicles'),

  history: (vehicleId: string, from: Date, to: Date, maxPoints: number) => {
    const query = new URLSearchParams({
      from: from.toISOString(),
      to: to.toISOString(),
      maxPoints: String(maxPoints),
    })
    return request<Reading[]>(`/api/vehicles/${vehicleId}/telemetry?${query}`)
  },

  /** Con `since` devuelve solo las alertas modificadas desde esa fecha (sincronización por deltas). */
  alerts: (since?: string) =>
    request<Alert[]>(since ? `/api/alerts?${new URLSearchParams({ since })}` : '/api/alerts'),

  acknowledgeAlert: (alertId: string) => request<Alert>(`/api/alerts/${alertId}/ack`, { method: 'POST' }),
}
