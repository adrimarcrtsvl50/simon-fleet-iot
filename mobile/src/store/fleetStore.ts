import AsyncStorage from '@react-native-async-storage/async-storage'
import { useSyncExternalStore } from 'react'
import type { Alert, OutboxItem, TelemetryPoint, Vehicle } from '../types'

export type RealtimeStatus = 'idle' | 'connecting' | 'open' | 'closed'

/** Lo que se guarda en el dispositivo y sobrevive a cerrar la app. */
interface PersistedState {
  ownerUserId: string | null
  vehicles: Record<string, Vehicle>
  alerts: Record<string, Alert>
  telemetry: Record<string, TelemetryPoint[]>
  outbox: OutboxItem[]
  lastSyncAt: number | null
}

export interface FleetState extends PersistedState {
  hydrated: boolean
  online: boolean
  realtime: RealtimeStatus
}

const STORAGE_KEY = 'simonfleet.cache.v1'
const SAVE_DEBOUNCE_MS = 400
const TELEMETRY_RETENTION_MS = 25 * 60 * 60 * 1000
const TELEMETRY_MAX_POINTS = 1500

const emptyCache: PersistedState = {
  ownerUserId: null,
  vehicles: {},
  alerts: {},
  telemetry: {},
  outbox: [],
  lastSyncAt: null,
}

let state: FleetState = { ...emptyCache, hydrated: false, online: true, realtime: 'idle' }
const listeners = new Set<() => void>()
let saveTimer: ReturnType<typeof setTimeout> | undefined

function persistSoon(): void {
  clearTimeout(saveTimer)
  saveTimer = setTimeout(() => void fleetStore.flush(), SAVE_DEBOUNCE_MS)
}

/**
 * Almacén local de la app: estado en memoria que se guarda en AsyncStorage. Igual que IndexedDB en
 * la web, es la FUENTE DE VERDAD de la interfaz: las pantallas solo leen de aquí y la red (REST y
 * WebSocket) se limita a actualizarlo. Sin conexión, la app sigue mostrando lo último guardado.
 */
export const fleetStore = {
  get: (): FleetState => state,

  set(patch: Partial<FleetState> | ((current: FleetState) => Partial<FleetState>)): void {
    const changes = typeof patch === 'function' ? patch(state) : patch
    state = { ...state, ...changes }
    listeners.forEach((listener) => listener())
    if (state.hydrated) persistSoon()
  },

  subscribe(listener: () => void): () => void {
    listeners.add(listener)
    return () => listeners.delete(listener)
  },

  /** Carga del disco lo guardado en la sesión anterior. */
  async hydrate(): Promise<void> {
    let cached: Partial<PersistedState> = {}
    try {
      const raw = await AsyncStorage.getItem(STORAGE_KEY)
      if (raw) cached = JSON.parse(raw) as Partial<PersistedState>
    } catch {
      // Una caché corrupta no debe impedir abrir la app: se empieza de cero.
    }
    state = { ...state, ...emptyCache, ...cached, hydrated: true }
    listeners.forEach((listener) => listener())
  },

  /** Escribe ya en disco (sin esperar al temporizador). */
  async flush(): Promise<void> {
    clearTimeout(saveTimer)
    // Solo lo persistente: el estado de la conexión se recalcula en cada arranque.
    const { ownerUserId, vehicles, alerts, telemetry, outbox, lastSyncAt } = state
    const persisted: PersistedState = { ownerUserId, vehicles, alerts, telemetry, outbox, lastSyncAt }
    await AsyncStorage.setItem(STORAGE_KEY, JSON.stringify(persisted))
  },

  /** Borra todos los datos locales (cierre de sesión o cambio de usuario). */
  async clear(): Promise<void> {
    clearTimeout(saveTimer)
    state = { ...state, ...emptyCache }
    listeners.forEach((listener) => listener())
    await AsyncStorage.removeItem(STORAGE_KEY)
  },
}

/** Lee una parte del almacén. El selector debe devolver una referencia estable (un campo del estado). */
export function useFleet<T>(selector: (current: FleetState) => T): T {
  return useSyncExternalStore(fleetStore.subscribe, () => selector(state))
}

/** Fusiona puntos nuevos con los guardados: sin duplicados, en orden y con tamaño acotado. */
export function mergeTelemetry(
  existing: TelemetryPoint[] | undefined,
  incoming: TelemetryPoint[],
  now: number = Date.now(),
): TelemetryPoint[] {
  const byTime = new Map<number, TelemetryPoint>()
  for (const point of existing ?? []) byTime.set(point.t, point)
  for (const point of incoming) byTime.set(point.t, point)

  const cutoff = now - TELEMETRY_RETENTION_MS
  return [...byTime.values()]
    .filter((point) => point.t >= cutoff)
    .sort((a, b) => a.t - b.t)
    .slice(-TELEMETRY_MAX_POINTS)
}
