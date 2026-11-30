import { sessionStore } from '../auth/session'
import { API_URL } from '../config'
import { ensureLocalNetworkAccess } from '../lib/localNetwork'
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
  constructor(message = 'No hay conexión con el servidor.') {
    super(message)
    this.name = 'NetworkError'
  }
}

/** El servidor está en la red local y Android no deja llegar a ella sin el permiso del usuario. */
export class LocalNetworkBlockedError extends NetworkError {
  constructor() {
    super('Android bloquea el acceso a la red local.')
    this.name = 'LocalNetworkBlockedError'
  }
}

const REQUEST_TIMEOUT_MS = 10_000

let onUnauthorized: () => void = () => {}

export function setUnauthorizedHandler(handler: () => void): void {
  onUnauthorized = handler
}

interface RequestOptions {
  method?: 'GET' | 'POST'
  body?: unknown
  authenticated?: boolean
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = 'GET', body, authenticated = true } = options
  const headers: Record<string, string> = { accept: 'application/json' }
  if (body !== undefined) headers['content-type'] = 'application/json'

  const token = authenticated ? (sessionStore.get()?.accessToken ?? null) : null
  if (token) headers.authorization = `Bearer ${token}`

  // Antes de arrancar el reloj: el usuario puede tardar en responder al diálogo del permiso.
  const localNetworkAllowed = await ensureLocalNetworkAccess(API_URL)

  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), REQUEST_TIMEOUT_MS)

  let response: Response
  try {
    response = await fetch(`${API_URL}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: controller.signal,
    })
  } catch {
    throw localNetworkAllowed ? new NetworkError() : new LocalNetworkBlockedError()
  } finally {
    clearTimeout(timeout)
  }

  // Solo cuenta como sesión caducada si el token rechazado sigue siendo el vigente.
  if (response.status === 401 && token && token === sessionStore.get()?.accessToken) onUnauthorized()
  if (!response.ok) throw new ApiError(response.status, await readProblem(response))

  return response.status === 204 ? (undefined as T) : ((await response.json()) as T)
}

async function readProblem(response: Response): Promise<string> {
  try {
    const problem = (await response.json()) as { title?: string; detail?: string }
    return problem.detail ?? problem.title ?? `Error ${response.status}`
  } catch {
    return `Error ${response.status}`
  }
}

const query = (params: Record<string, string>) =>
  Object.entries(params)
    .map(([key, value]) => `${key}=${encodeURIComponent(value)}`)
    .join('&')

export const api = {
  login: (email: string, password: string) =>
    request<Session>('/api/auth/login', { method: 'POST', body: { email, password }, authenticated: false }),

  vehicles: () => request<Vehicle[]>('/api/vehicles'),

  history: (vehicleId: string, from: Date, to: Date, maxPoints: number) =>
    request<Reading[]>(
      `/api/vehicles/${vehicleId}/telemetry?${query({
        from: from.toISOString(),
        to: to.toISOString(),
        maxPoints: String(maxPoints),
      })}`,
    ),

  /** Instantánea de las alertas más recientes (activas y resueltas). */
  alerts: () => request<Alert[]>('/api/alerts'),

  acknowledgeAlert: (alertId: string) => request<Alert>(`/api/alerts/${alertId}/ack`, { method: 'POST' }),

  registerPushToken: (token: string) => request<void>('/api/push-tokens', { method: 'POST', body: { token } }),

  unregisterPushToken: (token: string) =>
    request<void>('/api/push-tokens/unregister', { method: 'POST', body: { token } }),
}
