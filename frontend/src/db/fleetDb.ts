import Dexie, { type EntityTable, type Table } from 'dexie'
import type { Alert, OutboxItem, TelemetryPoint, Vehicle } from '../types'

export interface MetaEntry {
  key: string
  value: string | number
}

/** Claves de la tabla meta: dueño de la caché y última sincronización confirmada. */
export const META = {
  ownerUserId: 'ownerUserId',
  lastSyncAt: 'lastSyncAt',
} as const

/**
 * IndexedDB es la fuente de la interfaz. REST y WebSocket solo la actualizan,
 * así que la aplicación se ve igual con o sin conexión.
 */
export type FleetDb = Dexie & {
  vehicles: EntityTable<Vehicle, 'id'>
  telemetry: Table<TelemetryPoint, [string, number]>
  alerts: EntityTable<Alert, 'id'>
  outbox: EntityTable<OutboxItem, 'id'>
  meta: EntityTable<MetaEntry, 'key'>
}

export function createFleetDb(name = 'simon-fleet'): FleetDb {
  const database = new Dexie(name) as FleetDb
  database.version(1).stores({
    vehicles: 'id',
    telemetry: '[vehicleId+t]',
    alerts: 'id, updatedAt',
    outbox: '++id, alertId',
    meta: 'key',
  })
  return database
}

export const db = createFleetDb()

export async function getMeta<T extends string | number>(key: string): Promise<T | undefined> {
  return (await db.meta.get(key))?.value as T | undefined
}

export async function setMeta(key: string, value: string | number): Promise<void> {
  await db.meta.put({ key, value })
}

/** Borra todos los datos locales. Se usa al cerrar sesión o al cambiar de usuario. */
export async function clearLocalData(): Promise<void> {
  await db.transaction('rw', [db.vehicles, db.telemetry, db.alerts, db.outbox, db.meta], () =>
    Promise.all([db.vehicles.clear(), db.telemetry.clear(), db.alerts.clear(), db.outbox.clear(), db.meta.clear()]))
}
