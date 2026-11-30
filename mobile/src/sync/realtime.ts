import type { ServerMessage } from '../types'
import type { RealtimeStatus } from '../store/fleetStore'

/**
 * Tope de la espera entre reintentos. Es también lo máximo que tarda la app en enterarse de que el
 * servidor ha vuelto: con 30 s la cola de pendientes podía quedarse medio minuto sin enviarse.
 */
const MAX_BACKOFF_MS = 10_000
const HEARTBEAT_INTERVAL_MS = 20_000
const SILENCE_LIMIT_MS = 50_000
/**
 * Código de cierre con el que el servidor rechaza un token inválido, expirado o de un usuario que
 * ya no existe.
 */
const POLICY_VIOLATION = 1008

/**
 * Espera antes del intento número `attempt` (0, 1, 2…): crece de forma exponencial hasta 10 s y
 * lleva un componente aleatorio para que, si el servidor se cae, todos los clientes no vuelvan a la vez.
 */
export function reconnectDelay(attempt: number, random: () => number = Math.random): number {
  const ceiling = Math.min(MAX_BACKOFF_MS, 1000 * 2 ** attempt)
  return ceiling / 2 + random() * (ceiling / 2)
}

export interface RealtimeHandlers {
  getToken: () => string | null
  onStatus: (status: RealtimeStatus) => void
  /** El servidor aceptó el token: buen momento para ponerse al día de lo ocurrido sin conexión. */
  onReady: () => void
  onMessage: (message: ServerMessage) => void
  /** El servidor rechazó el token: hay que volver a iniciar sesión. */
  onUnauthorized: () => void
}

type SocketFactory = (url: string) => WebSocket

/**
 * Cliente WebSocket resistente a cortes: se autentica con el primer mensaje, detecta conexiones
 * «zombis» con un latido y se reconecta solo con espera exponencial.
 */
export class RealtimeClient {
  private readonly url: string
  private readonly handlers: RealtimeHandlers
  private readonly createSocket: SocketFactory

  private socket: WebSocket | null = null
  private attempt = 0
  private running = false
  private lastMessageAt = 0
  private reconnectTimer: ReturnType<typeof setTimeout> | undefined
  private heartbeatTimer: ReturnType<typeof setInterval> | undefined

  constructor(
    url: string,
    handlers: RealtimeHandlers,
    createSocket: SocketFactory = (socketUrl) => new WebSocket(socketUrl),
  ) {
    this.url = url
    this.handlers = handlers
    this.createSocket = createSocket
  }

  start(): void {
    if (this.running) return
    this.running = true
    this.connect()
  }

  stop(): void {
    this.running = false
    this.clearTimers()
    this.socket?.close(1000)
    this.socket = null
    this.handlers.onStatus('idle')
  }

  /** La red ha vuelto: se reintenta ya, sin esperar a que venza el temporizador. */
  reconnectNow(): void {
    if (!this.running || this.socket) return
    this.attempt = 0
    clearTimeout(this.reconnectTimer)
    this.connect()
  }

  /** La red se ha ido: se suelta la conexión sin programar reintentos (lo hará `reconnectNow`). */
  suspend(): void {
    this.clearTimers()
    this.detach()?.close()
    this.handlers.onStatus('closed')
  }

  private connect(): void {
    const token = this.handlers.getToken()
    if (!this.running || !token) return

    this.handlers.onStatus('connecting')
    const socket = this.createSocket(this.url)
    this.socket = socket

    socket.onopen = () => socket.send(JSON.stringify({ type: 'auth', token }))

    socket.onmessage = (event) => {
      this.lastMessageAt = Date.now()
      const message = parse(event.data)
      if (!message) return

      if (message.type === 'ready') {
        this.attempt = 0
        this.startHeartbeat()
        this.handlers.onStatus('open')
        this.handlers.onReady()
      } else if (message.type !== 'pong') {
        this.handlers.onMessage(message)
      }
    }

    socket.onclose = (event) => {
      if (this.socket !== socket) return
      this.detach()
      this.clearTimers()
      this.handlers.onStatus('closed')

      if (event.code === POLICY_VIOLATION) {
        this.running = false
        this.handlers.onUnauthorized()
      } else if (this.running) {
        this.reconnectTimer = setTimeout(() => this.connect(), reconnectDelay(this.attempt++))
      }
    }
  }

  /**
   * Un WebSocket puede quedarse «abierto» sin transportar nada (wifi caída, portátil suspendido).
   * Si el servidor lleva demasiado tiempo en silencio se cierra a mano para forzar la reconexión.
   */
  private startHeartbeat(): void {
    clearInterval(this.heartbeatTimer)
    this.lastMessageAt = Date.now()

    this.heartbeatTimer = setInterval(() => {
      const socket = this.socket
      if (!socket) return

      if (Date.now() - this.lastMessageAt > SILENCE_LIMIT_MS) {
        socket.close()
      } else if (socket.readyState === WebSocket.OPEN) {
        socket.send(JSON.stringify({ type: 'ping' }))
      }
    }, HEARTBEAT_INTERVAL_MS)
  }

  /** Desvincula el socket actual para que sus eventos tardíos se ignoren. */
  private detach(): WebSocket | null {
    const socket = this.socket
    this.socket = null
    return socket
  }

  private clearTimers(): void {
    clearTimeout(this.reconnectTimer)
    clearInterval(this.heartbeatTimer)
  }
}

function parse(data: unknown): ServerMessage | null {
  if (typeof data !== 'string') return null
  try {
    const message = JSON.parse(data) as ServerMessage
    return typeof message?.type === 'string' ? message : null
  } catch {
    return null
  }
}
