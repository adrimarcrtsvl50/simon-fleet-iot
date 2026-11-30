import AsyncStorage from '@react-native-async-storage/async-storage'
import { api, ApiError, NetworkError } from '../api/client'
import { fleetStore, mergeTelemetry } from '../store/fleetStore'
import type { Alert, TelemetryPoint, Vehicle } from '../types'
import { acknowledgeAlert, applyServerMessage, flushOutbox, syncAll, syncAlerts } from './fleetSync'

jest.mock('@react-native-async-storage/async-storage', () =>
  require('@react-native-async-storage/async-storage/jest/async-storage-mock'),
)
jest.mock('expo-secure-store', () => ({
  getItemAsync: jest.fn(),
  setItemAsync: jest.fn(),
  deleteItemAsync: jest.fn(),
}))

const vehicle = (overrides: Partial<Vehicle> = {}): Vehicle => ({
  id: 'vehicle-1',
  deviceId: 'DEV-****-XC54',
  plate: 'JKL-512',
  name: 'Van 02',
  tankCapacityLiters: 70,
  lastReading: {
    recordedAt: new Date().toISOString(),
    latitude: 4.65,
    longitude: -74.06,
    speedKmh: 42,
    fuelLiters: 35,
    temperatureC: 88,
  },
  prediction: null,
  ...overrides,
})

const telemetryPoint = (t: number): TelemetryPoint => ({
  vehicleId: 'v',
  t,
  latitude: 0,
  longitude: 0,
  speedKmh: 0,
  fuelLiters: 0,
  temperatureC: 0,
})

const alphabetically = (a: string, b: string) => a.localeCompare(b)

const alert = (overrides: Partial<Alert> = {}): Alert => ({
  id: 'alert-1',
  vehicleId: 'vehicle-1',
  vehicleName: 'Camión 01',
  plate: 'WTR-407',
  deviceId: 'DEV-9K2M-TR07',
  type: 'lowFuelPredicted',
  severity: 'warning',
  message: 'Autonomía estimada de 55 min.',
  autonomyHours: 0.92,
  fuelLiters: 33,
  createdAt: '2026-11-27T12:00:00+00:00',
  updatedAt: '2026-11-27T12:00:00+00:00',
  acknowledgedAt: null,
  resolvedAt: null,
  ...overrides,
})

beforeEach(async () => {
  jest.restoreAllMocks()
  await AsyncStorage.clear()
  await fleetStore.hydrate()
  await fleetStore.clear()
})

describe('cola de salida en el móvil', () => {
  it('sin conexión conserva el reconocimiento y lo envía al volver la red', async () => {
    fleetStore.set({ alerts: { 'alert-1': alert() } })
    const send = jest.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new NetworkError())

    await acknowledgeAlert('alert-1')

    expect(fleetStore.get().outbox).toHaveLength(1)
    expect(fleetStore.get().outbox[0]).toMatchObject({ alertId: 'alert-1', attempts: 1 })
    expect(fleetStore.get().alerts['alert-1'].acknowledgedAt).toBeNull()

    send.mockResolvedValue(alert({ acknowledgedAt: '2026-11-27T12:09:00+00:00' }))
    await flushOutbox()

    expect(fleetStore.get().outbox).toHaveLength(0)
    expect(fleetStore.get().alerts['alert-1'].acknowledgedAt).toBe('2026-11-27T12:09:00+00:00')
  })

  it('la acción pendiente queda escrita en el dispositivo y sobrevive a cerrar la app', async () => {
    jest.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new NetworkError())
    await acknowledgeAlert('alert-1')
    await fleetStore.flush()

    // Se simula un reinicio: el estado en memoria se pierde y se vuelve a leer del disco.
    fleetStore.set({ outbox: [] })
    await fleetStore.hydrate()

    expect(fleetStore.get().outbox.map((item) => item.alertId)).toEqual(['alert-1'])
  })

  it('no encola dos veces la misma alerta', async () => {
    jest.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new NetworkError())

    await acknowledgeAlert('alert-1')
    await acknowledgeAlert('alert-1')

    expect(fleetStore.get().outbox).toHaveLength(1)
  })

  it('descarta lo que el servidor nunca aceptará, pero conserva lo que falla por sesión caducada', async () => {
    const send = jest.spyOn(api, 'acknowledgeAlert').mockRejectedValue(new ApiError(404, 'No existe'))
    await acknowledgeAlert('alerta-borrada')
    expect(fleetStore.get().outbox).toHaveLength(0)

    send.mockRejectedValue(new ApiError(401, 'No autorizado'))
    await acknowledgeAlert('alert-1')
    expect(fleetStore.get().outbox).toHaveLength(1)
  })
})

describe('sincronización en el móvil', () => {
  it('un mensaje en vivo actualiza el vehículo y añade el punto al histórico', () => {
    applyServerMessage({ type: 'vehicle', vehicle: vehicle() })
    applyServerMessage({
      type: 'vehicle',
      vehicle: vehicle({
        lastReading: { ...vehicle().lastReading!, recordedAt: new Date(Date.now() + 5000).toISOString(), fuelLiters: 34.9 },
      }),
    })

    expect(fleetStore.get().vehicles['vehicle-1'].lastReading?.fuelLiters).toBeCloseTo(34.9)
    expect(fleetStore.get().telemetry['vehicle-1']).toHaveLength(2)
    expect(fleetStore.get().lastSyncAt).not.toBeNull()
  })

  it('un operador nunca pide alertas', async () => {
    jest.spyOn(api, 'vehicles').mockResolvedValue([vehicle()])
    jest.spyOn(api, 'history').mockResolvedValue([])
    const fetchAlerts = jest.spyOn(api, 'alerts')

    await syncAll(false)

    expect(fetchAlerts).not.toHaveBeenCalled()
    expect(Object.keys(fleetStore.get().vehicles)).toEqual(['vehicle-1'])
  })

  it('una alerta que el servidor ya no tiene desaparece del teléfono', async () => {
    // Caso real: se reinició la base de datos del servidor y la app conservaba la alerta antigua.
    fleetStore.set({ alerts: { vieja: alert({ id: 'vieja' }), vigente: alert({ id: 'vigente' }) } })
    jest.spyOn(api, 'alerts').mockResolvedValue([alert({ id: 'vigente', severity: 'critical' })])

    await syncAlerts()

    expect(Object.keys(fleetStore.get().alerts)).toEqual(['vigente'])
    expect(fleetStore.get().alerts.vigente.severity).toBe('critical')
  })

  it('no borra ni pisa lo que llegó en vivo mientras se descargaba la instantánea', async () => {
    const stale = alert({ id: 'conocida', updatedAt: '2026-11-27T12:00:00+00:00' })
    const acknowledged = alert({
      id: 'conocida',
      updatedAt: '2026-11-27T12:00:30+00:00',
      acknowledgedAt: '2026-11-27T12:00:30+00:00',
    })
    jest.spyOn(api, 'alerts').mockImplementation(async () => {
      applyServerMessage({ type: 'alert', alert: alert({ id: 'recien-creada' }) })
      applyServerMessage({ type: 'alert', alert: acknowledged })
      return [stale]
    })

    await syncAlerts()

    expect(Object.keys(fleetStore.get().alerts).sort(alphabetically)).toEqual(['conocida', 'recien-creada'])
    expect(fleetStore.get().alerts.conocida.acknowledgedAt).toBe('2026-11-27T12:00:30+00:00')
  })

  it('al sincronizar la flota se descarta la telemetría de vehículos que ya no existen', async () => {
    jest.spyOn(api, 'history').mockResolvedValue([])
    jest.spyOn(api, 'vehicles').mockResolvedValueOnce([vehicle({ id: 'retirado' }), vehicle()])
    await syncAll(false)
    expect(Object.keys(fleetStore.get().telemetry).sort(alphabetically)).toEqual(['retirado', 'vehicle-1'])

    jest.spyOn(api, 'vehicles').mockResolvedValueOnce([vehicle()])
    await syncAll(false)

    expect(Object.keys(fleetStore.get().telemetry)).toEqual(['vehicle-1'])
  })

  it('la caché de telemetría no duplica, queda ordenada y descarta lo antiguo', () => {
    const now = Date.parse('2026-11-27T12:00:00Z')

    const merged = mergeTelemetry(
      [telemetryPoint(now - 60_000), telemetryPoint(now - 26 * 3_600_000)],
      [telemetryPoint(now - 30_000), telemetryPoint(now - 60_000), telemetryPoint(now - 90_000)],
      now,
    )

    expect(merged.map((item) => item.t)).toEqual([now - 90_000, now - 60_000, now - 30_000])
  })
})
