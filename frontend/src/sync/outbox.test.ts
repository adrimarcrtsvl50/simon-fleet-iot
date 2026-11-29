import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, NetworkError } from '../api/client'
import { clearLocalData, db } from '../db/fleetDb'
import { makeAlert } from '../test/factories'
import { acknowledgeAlert, flushOutbox } from './outbox'

describe('cola de salida (outbox)', () => {
  beforeEach(async () => {
    await clearLocalData()
  })

  it('con conexión envía el reconocimiento y vacía la cola', async () => {
    const acknowledged = makeAlert({ acknowledgedAt: '2026-11-27T12:05:00+00:00' })
    await db.alerts.put(makeAlert())
    const send = vi.spyOn(api, 'acknowledgeAlert').mockResolvedValue(acknowledged)

    await acknowledgeAlert('alert-1')

    expect(send).toHaveBeenCalledWith('alert-1')
    expect(await db.outbox.count()).toBe(0)
    expect((await db.alerts.get('alert-1'))?.acknowledgedAt).toBe('2026-11-27T12:05:00+00:00')
  })

  it('sin conexión conserva la acción y la reenvía al reconectar', async () => {
    await db.alerts.put(makeAlert())
    const send = vi.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new NetworkError())

    await acknowledgeAlert('alert-1')

    expect(await db.outbox.count()).toBe(1)
    expect((await db.outbox.toArray())[0]).toMatchObject({ alertId: 'alert-1', attempts: 1 })
    expect((await db.alerts.get('alert-1'))?.acknowledgedAt).toBeNull()

    // Vuelve la conexión.
    send.mockResolvedValue(makeAlert({ acknowledgedAt: '2026-11-27T12:09:00+00:00' }))
    await flushOutbox()

    expect(await db.outbox.count()).toBe(0)
    expect((await db.alerts.get('alert-1'))?.acknowledgedAt).toBe('2026-11-27T12:09:00+00:00')
  })

  it('no encola dos veces la misma alerta', async () => {
    vi.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new NetworkError())

    await acknowledgeAlert('alert-1')
    await acknowledgeAlert('alert-1')

    expect(await db.outbox.count()).toBe(1)
  })

  it('respeta el orden y se detiene en el primer fallo transitorio', async () => {
    const send = vi.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new NetworkError())
    await acknowledgeAlert('alert-1')
    await acknowledgeAlert('alert-2')
    send.mockClear()

    send.mockRejectedValue(new ApiError(503, 'Servicio no disponible'))
    await flushOutbox()

    // Solo se intentó la primera: la segunda espera su turno.
    expect(send).toHaveBeenCalledTimes(1)
    expect(send).toHaveBeenCalledWith('alert-1')
    expect(await db.outbox.count()).toBe(2)
  })

  it('descarta lo que el servidor nunca aceptará para no bloquear la cola', async () => {
    const send = vi.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new NetworkError())
    await acknowledgeAlert('alerta-borrada')
    await acknowledgeAlert('alert-2')

    send.mockImplementation(async (alertId) => {
      if (alertId === 'alerta-borrada') throw new ApiError(404, 'No existe')
      return makeAlert({ id: alertId, acknowledgedAt: '2026-11-27T12:10:00+00:00' })
    })
    await flushOutbox()

    expect(await db.outbox.count()).toBe(0)
    expect((await db.alerts.get('alert-2'))?.acknowledgedAt).not.toBeNull()
  })

  it('una sesión caducada (401) no pierde la acción', async () => {
    vi.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new ApiError(401, 'No autorizado'))

    await acknowledgeAlert('alert-1')

    expect(await db.outbox.count()).toBe(1)
  })

  it('las llamadas simultáneas comparten un solo envío', async () => {
    await db.outbox.add({ kind: 'ackAlert', alertId: 'alert-1', createdAt: new Date().toISOString(), attempts: 0 })
    const send = vi.spyOn(api, 'acknowledgeAlert').mockResolvedValue(makeAlert({ acknowledgedAt: 'x' }))

    await Promise.all([flushOutbox(), flushOutbox(), flushOutbox()])

    expect(send).toHaveBeenCalledTimes(1)
  })
})
