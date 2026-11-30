import { FuelStatusPill } from '../../components/StatusPill'
import { formatAgo, formatAutonomy, formatDecimal, formatInteger } from '../../lib/format'
import type { Vehicle } from '../../types'

interface VehicleListProps {
  vehicles: Vehicle[]
  selectedId: string | null
  /** Reloj del padre, para que «hace 12 s» avance sin que cada tarjeta tenga su propio temporizador. */
  now: number
  onSelect: (vehicleId: string) => void
}

/** Columna izquierda del panel. Vacía hasta la primera sincronización (también si se abre sin red y no hay caché). */
export function VehicleList({ vehicles, selectedId, now, onSelect }: Readonly<VehicleListProps>) {
  if (vehicles.length === 0) {
    return (
      <div className="empty">
        <p>Todavía no hay vehículos guardados.</p>
        <p className="muted">Aparecerán en cuanto haya conexión con el servidor.</p>
      </div>
    )
  }

  return (
    <ul className="vehicle-list">
      {vehicles.map((vehicle) => (
        <li key={vehicle.id}>
          <VehicleCard
            vehicle={vehicle}
            selected={vehicle.id === selectedId}
            now={now}
            onSelect={() => onSelect(vehicle.id)}
          />
        </li>
      ))}
    </ul>
  )
}

interface VehicleCardProps {
  vehicle: Vehicle
  selected: boolean
  now: number
  onSelect: () => void
}

/** Una fila de la flota. `prediction` llega en null si el usuario no es admin: el servidor no la envía. */
function VehicleCard({ vehicle, selected, now, onSelect }: Readonly<VehicleCardProps>) {
  const reading = vehicle.lastReading
  const prediction = vehicle.prediction
  // Porcentaje del tanque para la barra. Se capa a 100 por si una lectura supera la capacidad declarada.
  const fuelPercent = reading ? Math.min(100, (reading.fuelLiters / vehicle.tankCapacityLiters) * 100) : 0

  return (
    <button type="button" className="vehicle-card" aria-pressed={selected} onClick={onSelect}>
      <div className="vehicle-card__top">
        <span className="vehicle-card__name">{vehicle.name}</span>
        {prediction && <FuelStatusPill status={prediction.status} />}
      </div>

      <div className="vehicle-card__meta">
        <span>{vehicle.plate}</span>
        <span className="mono" title="ID del dispositivo">
          {vehicle.deviceId}
        </span>
      </div>

      {reading ? (
        <>
          <div className="vehicle-card__row">
            <span>
              {formatDecimal(reading.fuelLiters)} L · {formatInteger(fuelPercent)} %
            </span>
            <span>{formatInteger(reading.speedKmh)} km/h</span>
          </div>
          <div
            className="meter"
            data-status={prediction?.status}
            role="meter"
            aria-label="Nivel de combustible"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={Math.round(fuelPercent)}
          >
            <div className="meter__fill" style={{ width: `${fuelPercent}%` }} />
          </div>
          <div className="vehicle-card__row muted">
            <span>{prediction ? `Autonomía: ${formatAutonomy(prediction.autonomyHours)}` : ''}</span>
            <span>{formatAgo(new Date(reading.recordedAt).getTime(), now)}</span>
          </div>
        </>
      ) : (
        <div className="vehicle-card__row muted">Sin lecturas todavía</div>
      )}
    </button>
  )
}
