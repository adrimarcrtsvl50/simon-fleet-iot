import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api, NetworkError } from '../api/client'
import { clearLocalData, db, getMeta, META } from '../db/fleetDb'
import { makeAlert, makeVehicle } from '../test/factories'
import { connectionStore } from './connectionStore'
import { applyServerMessage, pruneTelemetry, syncAlerts, syncAll, syncHistory, syncVehicles } from './fleetSync'

describe('sincronización con el servidor', () => {
  beforeEach(async () => {
    await clearLocalData()
    connectionStore.set({ lastSyncAt: null })
  })

  it('guarda la flota en IndexedDB y registra la hora de sincronización', async () => {
    vi.spyOn(api, 'vehicles').mockResolvedValue([makeVehicle(), makeVehicle({ id: 'vehicle-2', name: 'Bus 04' })])

    await syncVehicles()

    expect(await db.vehicles.count()).toBe(2)
    expect(await db.telemetry.count()).toBe(2)
    expect(await getMeta<number>(META.lastSyncAt)).toBeGreaterThan(0)
    expect(connectionStore.get().lastSyncAt).not.toBeNull()
  })

  it('si la red falla, los datos guardados siguen disponibles', async () => {
    vi.spyOn(api, 'vehicles').mockResolvedValueOnce([makeVehicle()])
    await syncVehicles()

    vi.spyOn(api, 'vehicles').mockRejectedValue(new NetworkError())
    await expect(syncVehicles()).rejects.toBeInstanceOf(NetworkError)

    expect((await db.vehicles.get('vehicle-1'))?.name).toBe('Van 02')
  })

  it('elimina de la caché los vehículos que ya no existen en el servidor', async () => {
    vi.spyOn(api, 'vehicles').mockResolvedValueOnce([makeVehicle(), makeVehicle({ id: 'vehicle-2' })])
    await syncVehicles()

    vi.spyOn(api, 'vehicles').mockResolvedValueOnce([makeVehicle()])
    await syncVehicles()

    expect(await db.vehicles.toCollection().primaryKeys()).toEqual(['vehicle-1'])
  })

  it('una alerta que el servidor ya no tiene desaparece de la caché', async () => {
    // Caso real: se reinició la base de datos del servidor y el navegador conservaba la alerta antigua.
    await db.alerts.bulkPut([makeAlert({ id: 'de-la-base-anterior' }), makeAlert({ id: 'vigente' })])
    vi.spyOn(api, 'alerts').mockResolvedValue([makeAlert({ id: 'vigente', severity: 'critical' })])

    await syncAlerts()

    expect(await db.alerts.toCollection().primaryKeys()).toEqual(['vigente'])
    expect((await db.alerts.get('vigente'))?.severity).toBe('critical')
  })

  it('si el servidor no tiene alertas, la caché queda vacía', async () => {
    await db.alerts.put(makeAlert())
    vi.spyOn(api, 'alerts').mockResolvedValue([])

    await syncAlerts()

    expect(await db.alerts.count()).toBe(0)
  })

  it('no borra una alerta que llegó en vivo mientras se descargaba la instantánea', async () => {
    // La instantánea se pidió antes de que existiera la alerta; el mensaje en vivo llega primero.
    vi.spyOn(api, 'alerts').mockImplementation(async () => {
      await applyServerMessage({ type: 'alert', alert: makeAlert({ id: 'recien-creada' }) })
      return []
    })

    await syncAlerts()

    expect(await db.alerts.toCollection().primaryKeys()).toEqual(['recien-creada'])
  })

  it('la instantánea no pisa una versión más reciente recibida en vivo', async () => {
    const stale = makeAlert({ updatedAt: '2026-11-27T12:00:00+00:00' })
    const acknowledged = makeAlert({
      updatedAt: '2026-11-27T12:00:30+00:00',
      acknowledgedAt: '2026-11-27T12:00:30+00:00',
    })
    vi.spyOn(api, 'alerts').mockImplementation(async () => {
      await applyServerMessage({ type: 'alert', alert: acknowledged })
      return [stale]
    })

    await syncAlerts()

    expect((await db.alerts.get('alert-1'))?.acknowledgedAt).toBe('2026-11-27T12:00:30+00:00')
  })

  it('al sincronizar la flota se descarta la telemetría de vehículos que ya no existen', async () => {
    vi.spyOn(api, 'vehicles').mockResolvedValueOnce([makeVehicle({ id: 'retirado' }), makeVehicle()])
    await syncVehicles()

    vi.spyOn(api, 'vehicles').mockResolvedValueOnce([makeVehicle()])
    await syncVehicles()

    const remaining = await db.telemetry.toArray()
    expect(remaining.map((point) => point.vehicleId)).toEqual(['vehicle-1'])
  })

  it('un operador nunca pide alertas ni toca la cola de salida', async () => {
    vi.spyOn(api, 'vehicles').mockResolvedValue([makeVehicle()])
    vi.spyOn(api, 'history').mockResolvedValue([])
    const fetchAlerts = vi.spyOn(api, 'alerts')
    const acknowledge = vi.spyOn(api, 'acknowledgeAlert')

    await syncAll(false)

    expect(fetchAlerts).not.toHaveBeenCalled()
    expect(acknowledge).not.toHaveBeenCalled()
  })

  it('deja precargada la última hora de cada vehículo para poder verla sin conexión', async () => {
    vi.spyOn(api, 'vehicles').mockResolvedValue([makeVehicle(), makeVehicle({ id: 'vehicle-2' })])
    const fetchHistory = vi
      .spyOn(api, 'history')
      .mockRejectedValueOnce(new NetworkError())
      .mockResolvedValue([
        { ...makeVehicle().lastReading!, recordedAt: new Date(Date.now() - 30 * 60_000).toISOString() },
      ])

    await syncAll(false)

    // El fallo del primero no impide precargar el segundo.
    expect(fetchHistory).toHaveBeenCalledTimes(2)
    expect(await db.telemetry.where('[vehicleId+t]').between(['vehicle-2', 0], ['vehicle-2', Infinity]).count()).toBe(2)
  })

  it('al reconectar, un administrador sube primero lo pendiente y luego baja el estado', async () => {
    const order: string[] = []
    await db.outbox.add({ kind: 'ackAlert', alertId: 'alert-1', createdAt: new Date().toISOString(), attempts: 0 })
    vi.spyOn(api, 'acknowledgeAlert').mockImplementation(async () => {
      order.push('subir cambio pendiente')
      return makeAlert({ acknowledgedAt: '2026-11-27T12:10:00+00:00' })
    })
    vi.spyOn(api, 'vehicles').mockImplementation(async () => {
      order.push('bajar flota')
      return [makeVehicle()]
    })
    vi.spyOn(api, 'alerts').mockImplementation(async () => {
      order.push('bajar alertas')
      return []
    })
    vi.spyOn(api, 'history').mockResolvedValue([])

    await syncAll(true)

    expect(order).toEqual(['subir cambio pendiente', 'bajar flota', 'bajar alertas'])
  })

  it('el histórico descargado se fusiona con las lecturas en vivo sin duplicar', async () => {
    const reading = makeVehicle().lastReading!
    await applyServerMessage({ type: 'vehicle', vehicle: makeVehicle() })
    vi.spyOn(api, 'history').mockResolvedValue([
      reading,
      { ...reading, recordedAt: '2026-11-27T11:59:00+00:00', fuelLiters: 35.2 },
    ])

    await syncHistory('vehicle-1', 60 * 60 * 1000)

    expect(await db.telemetry.count()).toBe(2)
  })

  it('un mensaje en vivo actualiza el vehículo y añade el punto al histórico', async () => {
    await applyServerMessage({ type: 'vehicle', vehicle: makeVehicle() })
    await applyServerMessage({
      type: 'vehicle',
      vehicle: makeVehicle({
        lastReading: { ...makeVehicle().lastReading!, recordedAt: '2026-11-27T12:00:05+00:00', fuelLiters: 34.9 },
      }),
    })

    expect((await db.vehicles.get('vehicle-1'))?.lastReading?.fuelLiters).toBeCloseTo(34.9)
    expect(await db.telemetry.count()).toBe(2)
  })

  it('un mensaje de alerta se guarda o reemplaza la versión anterior', async () => {
    await applyServerMessage({ type: 'alert', alert: makeAlert() })
    await applyServerMessage({ type: 'alert', alert: makeAlert({ severity: 'critical' }) })

    expect(await db.alerts.count()).toBe(1)
    expect((await db.alerts.get('alert-1'))?.severity).toBe('critical')
  })

  it('descarta la telemetría de más de un día para acotar el almacenamiento', async () => {
    const now = Date.parse('2026-11-27T12:00:00Z')
    const point = { vehicleId: 'vehicle-1', latitude: 0, longitude: 0, speedKmh: 0, fuelLiters: 0, temperatureC: 0 }
    await db.telemetry.bulkPut([
      { ...point, t: now - 26 * 60 * 60 * 1000 },
      { ...point, t: now - 60 * 1000 },
    ])

    await pruneTelemetry(now)

    expect(await db.telemetry.count()).toBe(1)
  })
})
