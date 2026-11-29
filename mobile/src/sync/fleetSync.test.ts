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
        lastReading: { ...vehicle().lastReading!, recordedAt: new Date(Date.now() + 5_000).toISOString(), fuelLiters: 34.9 },
      }),
    })

    expect(fleetStore.get().vehicles['vehicle-1'].lastReading?.fuelLiters).toBe(34.9)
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

  it('las alertas se piden por deltas con el cursor del servidor', async () => {
    const fetchAlerts = jest
      .spyOn(api, 'alerts')
      .mockResolvedValueOnce([alert({ id: 'a' }), alert({ id: 'b', updatedAt: '2026-11-27T12:07:00+00:00' })])
      .mockResolvedValueOnce([])

    await syncAlerts()
    await syncAlerts()

    expect(fetchAlerts).toHaveBeenNthCalledWith(1, null)
    expect(fetchAlerts).toHaveBeenNthCalledWith(2, '2026-11-27T12:07:00+00:00')
    expect(Object.keys(fleetStore.get().alerts)).toHaveLength(2)
  })

  it('la caché de telemetría no duplica, queda ordenada y descarta lo antiguo', () => {
    const now = Date.parse('2026-11-27T12:00:00Z')
    const point = (t: number): TelemetryPoint => ({
      vehicleId: 'v',
      t,
      latitude: 0,
      longitude: 0,
      speedKmh: 0,
      fuelLiters: 0,
      temperatureC: 0,
    })

    const merged = mergeTelemetry(
      [point(now - 60_000), point(now - 26 * 3_600_000)],
      [point(now - 30_000), point(now - 60_000), point(now - 90_000)],
      now,
    )

    expect(merged.map((item) => item.t)).toEqual([now - 90_000, now - 60_000, now - 30_000])
  })
})
