import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { makeAlert } from '../test/factories'
import type { RealtimeStatus } from './connectionStore'
import { RealtimeClient, reconnectDelay, type RealtimeHandlers } from './realtime'

/** Sustituto mínimo de WebSocket que el test controla a mano. */
class FakeSocket {
  static readonly instances: FakeSocket[] = []

  sent: string[] = []
  readyState = 0
  onopen: (() => void) | null = null
  onmessage: ((event: { data: string }) => void) | null = null
  onclose: ((event: { code: number }) => void) | null = null

  constructor() {
    FakeSocket.instances.push(this)
  }

  send(data: string) {
    this.sent.push(data)
  }

  close(code = 1005) {
    this.readyState = 3
    this.onclose?.({ code })
  }

  open() {
    this.readyState = 1
    this.onopen?.()
  }

  receive(message: object) {
    this.onmessage?.({ data: JSON.stringify(message) })
  }
}

function setup() {
  const statuses: RealtimeStatus[] = []
  const handlers = {
    getToken: () => 'jwt-de-prueba',
    onStatus: (status) => statuses.push(status),
    onReady: vi.fn(),
    onMessage: vi.fn(),
    onUnauthorized: vi.fn(),
  } satisfies RealtimeHandlers

  const client = new RealtimeClient('wss://test/ws', handlers, () => new FakeSocket() as unknown as WebSocket)
  return { client, handlers, statuses, socket: () => FakeSocket.instances.at(-1)! }
}

/** Sin azar: el reintento espera siempre el máximo de su intervalo. */
const noJitter = () => 1

describe('espera entre reintentos', () => {
  it('crece de forma exponencial y se limita a 10 segundos', () => {
    expect(reconnectDelay(0, noJitter)).toBe(1000)
    expect(reconnectDelay(1, noJitter)).toBe(2000)
    expect(reconnectDelay(3, noJitter)).toBe(8000)
    expect(reconnectDelay(4, noJitter)).toBe(10_000)
    expect(reconnectDelay(10, noJitter)).toBe(10_000)
  })

  it('incluye un componente aleatorio entre la mitad y el total', () => {
    expect(reconnectDelay(2, () => 0)).toBe(2000)
    expect(reconnectDelay(2, () => 1)).toBe(4000)
  })
})

describe('cliente WebSocket', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    FakeSocket.instances.length = 0
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('se autentica con el primer mensaje, sin poner el token en la URL', () => {
    const { client, socket } = setup()

    client.start()
    socket().open()

    expect(JSON.parse(socket().sent[0])).toEqual({ type: 'auth', token: 'jwt-de-prueba' })
  })

  it('al recibir ready queda abierto y avisa para ponerse al día', () => {
    const { client, handlers, statuses, socket } = setup()

    client.start()
    socket().open()
    socket().receive({ type: 'ready', role: 'admin' })

    expect(statuses).toEqual(['connecting', 'open'])
    expect(handlers.onReady).toHaveBeenCalledOnce()
  })

  it('entrega los mensajes de datos e ignora los de control', () => {
    const { client, handlers, socket } = setup()
    client.start()
    socket().open()
    socket().receive({ type: 'ready', role: 'admin' })

    socket().receive({ type: 'pong' })
    socket().receive({ type: 'alert', alert: makeAlert() })
    socket().onmessage?.({ data: 'esto no es json' })

    expect(handlers.onMessage).toHaveBeenCalledOnce()
    expect(handlers.onMessage).toHaveBeenCalledWith({ type: 'alert', alert: makeAlert() })
  })

  it('se reconecta solo tras una caída', () => {
    const { client, statuses, socket } = setup()
    client.start()
    socket().open()
    socket().receive({ type: 'ready', role: 'user' })

    socket().close(1006)
    expect(statuses.at(-1)).toBe('closed')
    expect(FakeSocket.instances).toHaveLength(1)

    vi.advanceTimersByTime(1000)
    expect(FakeSocket.instances).toHaveLength(2)
    expect(statuses.at(-1)).toBe('connecting')
  })

  it('si el servidor rechaza el token no reintenta y pide volver a iniciar sesión', () => {
    const { client, handlers, socket } = setup()
    client.start()
    socket().open()

    socket().close(1008)
    vi.advanceTimersByTime(60_000)

    expect(handlers.onUnauthorized).toHaveBeenCalledOnce()
    expect(FakeSocket.instances).toHaveLength(1)
  })

  it('al volver la red reconecta de inmediato, sin esperar al temporizador', () => {
    const { client, socket } = setup()
    client.start()
    socket().open()
    socket().receive({ type: 'ready', role: 'user' })

    client.suspend()
    client.reconnectNow()

    expect(FakeSocket.instances).toHaveLength(2)
  })

  it('cierra una conexión que lleva demasiado tiempo en silencio', () => {
    const { client, statuses, socket } = setup()
    client.start()
    socket().open()
    socket().receive({ type: 'ready', role: 'user' })

    // Durante el primer minuto envía latidos; como nadie responde, termina cerrándola.
    vi.advanceTimersByTime(20_000)
    expect(JSON.parse(socket().sent.at(-1)!)).toEqual({ type: 'ping' })

    vi.advanceTimersByTime(40_000)
    expect(statuses).toContain('closed')
  })

  it('al detenerse no vuelve a conectar', () => {
    const { client, statuses, socket } = setup()
    client.start()
    socket().open()

    client.stop()
    vi.advanceTimersByTime(60_000)

    expect(statuses.at(-1)).toBe('idle')
    expect(FakeSocket.instances).toHaveLength(1)
  })
})
