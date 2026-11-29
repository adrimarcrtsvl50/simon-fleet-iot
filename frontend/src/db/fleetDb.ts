import Dexie, { type EntityTable, type Table } from 'dexie'
import type { Alert, OutboxItem, TelemetryPoint, Vehicle } from '../types'

export interface MetaEntry {
  key: string
  value: string | number
}

/** Claves de la tabla `meta`. */
export const META = {
  /** Usuario al que pertenecen los datos guardados. */
  ownerUserId: 'ownerUserId',
  /** Última vez que se confirmaron datos frescos del servidor (ms). */
  lastSyncAt: 'lastSyncAt',
  /** `updatedAt` más reciente recibido: cursor para pedir solo alertas nuevas. */
  alertsCursor: 'alertsCursor',
} as const

/**
 * Base de datos local (IndexedDB). Es la FUENTE DE VERDAD de la interfaz: los componentes solo leen
 * de aquí, y la red (REST y WebSocket) se limita a mantenerla al día. Por eso la aplicación funciona
 * igual con o sin conexión: sin red simplemente deja de actualizarse.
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
    // Clave compuesta: permite pedir «los puntos del vehículo X entre dos instantes» con un rango.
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
  await db.transaction('rw', [db.vehicles, db.telemetry, db.alerts, db.outbox, db.meta], async () => {
    await Promise.all([
      db.vehicles.clear(),
      db.telemetry.clear(),
      db.alerts.clear(),
      db.outbox.clear(),
      db.meta.clear(),
    ])
  })
}
