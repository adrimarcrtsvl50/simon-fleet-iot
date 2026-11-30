import { useLiveQuery } from 'dexie-react-hooks'
import { useEffect, useMemo, useState } from 'react'
import { FuelStatusPill } from '../../components/StatusPill'
import { db } from '../../db/fleetDb'
import { downsample } from '../../lib/downsample'
import { formatAutonomy, formatDecimal, formatInteger, formatTimeWithSeconds } from '../../lib/format'
import { useNow } from '../../lib/hooks'
import { useConnection } from '../../sync/connectionStore'
import { syncHistory } from '../../sync/fleetSync'
import type { Vehicle } from '../../types'
import { HistoryChart } from './HistoryChart'

const RANGES = [
  { label: '1 h', description: 'la última hora', ms: 60 * 60 * 1000 },
  { label: '6 h', description: 'las últimas 6 horas', ms: 6 * 60 * 60 * 1000 },
  { label: '24 h', description: 'las últimas 24 horas', ms: 24 * 60 * 60 * 1000 },
] as const

const CHART_MAX_POINTS = 240

/**
 * Panel inferior al elegir un vehículo: última lectura, predicción (solo si el servidor la envió)
 * y dos gráficos. Los puntos salen de IndexedDB; con el WebSocket abierto se pide el rango al API
 * y se fusiona con lo ya guardado, así el gráfico sigue ahí al perder la red.
 */
export function VehicleDetail({ vehicle }: Readonly<{ vehicle: Vehicle }>) {
  const [rangeIndex, setRangeIndex] = useState(0)
  const [showTable, setShowTable] = useState(false)
  const range = RANGES[rangeIndex]
  const { realtime } = useConnection()

  // La ventana de tiempo avanza cada 15 s para que el gráfico «camine» con las lecturas en vivo.
  const to = useNow(15_000)
  const from = to - range.ms

  // Con conexión se trae el histórico del servidor a IndexedDB; sin ella el gráfico usa lo guardado.
  useEffect(() => {
    if (realtime === 'open') void syncHistory(vehicle.id, range.ms).catch(() => {})
  }, [vehicle.id, range.ms, realtime])

  const stored = useLiveQuery(
    () => db.telemetry.where('[vehicleId+t]').between([vehicle.id, from], [vehicle.id, to], true, true).toArray(),
    [vehicle.id, from, to],
    [],
  )
  const points = useMemo(() => downsample(stored, from, to, CHART_MAX_POINTS), [stored, from, to])

  const reading = vehicle.lastReading
  const prediction = vehicle.prediction

  return (
    <section className="detail" aria-label={`Detalle de ${vehicle.name}`}>
      <header className="detail__header">
        <div>
          <h2>{vehicle.name}</h2>
          <p className="muted">
            {vehicle.plate} · <span className="mono">{vehicle.deviceId}</span>
          </p>
        </div>
        {prediction && <FuelStatusPill status={prediction.status} />}
      </header>

      {reading && (
        <div className="tiles">
          <Tile label="Velocidad" value={formatInteger(reading.speedKmh)} unit="km/h" />
          <Tile
            label="Combustible"
            value={formatDecimal(reading.fuelLiters)}
            unit={`L de ${formatInteger(vehicle.tankCapacityLiters)}`}
          />
          <Tile label="Temperatura del motor" value={formatInteger(reading.temperatureC)} unit="°C" />
          {prediction && (
            <>
              <Tile label="Autonomía estimada" value={formatAutonomy(prediction.autonomyHours)} />
              <Tile
                label="Consumo estimado"
                value={prediction.consumptionRateLph == null ? '—' : formatDecimal(prediction.consumptionRateLph)}
                unit={prediction.consumptionRateLph == null ? undefined : 'L/h'}
              />
            </>
          )}
        </div>
      )}

      <div className="filters">
        <div className="segmented" role="group" aria-label="Periodo del histórico">
          {RANGES.map((option, index) => (
            <button
              key={option.label}
              type="button"
              aria-pressed={index === rangeIndex}
              onClick={() => setRangeIndex(index)}
            >
              {option.label}
            </button>
          ))}
        </div>
        <button type="button" className="button button--small" onClick={() => setShowTable((visible) => !visible)}>
          {showTable ? 'Ocultar tabla' : 'Ver datos en tabla'}
        </button>
      </div>

      <div className="charts">
        <HistoryChart
          title="Velocidad"
          subtitle={`km/h durante ${range.description}`}
          unit="km/h"
          color="var(--series-speed)"
          points={points}
          valueKey="speedKmh"
          from={from}
          to={to}
        />
        <HistoryChart
          title="Combustible"
          subtitle={`Litros en el tanque durante ${range.description}`}
          unit="L"
          color="var(--series-fuel)"
          points={points}
          valueKey="fuelLiters"
          from={from}
          to={to}
          yMax={vehicle.tankCapacityLiters}
        />
      </div>

      {showTable && (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Hora</th>
                <th className="num">Velocidad (km/h)</th>
                <th className="num">Combustible (L)</th>
              </tr>
            </thead>
            <tbody>
              {[...points].reverse().map((point) => (
                <tr key={point.t}>
                  <td>{formatTimeWithSeconds(point.t)}</td>
                  <td className="num">{formatDecimal(point.speedKmh)}</td>
                  <td className="num">{formatDecimal(point.fuelLiters)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function Tile({ label, value, unit }: Readonly<{ label: string; value: string; unit?: string }>) {
  return (
    <div className="tile">
      <div className="tile__label">{label}</div>
      <div className="tile__value">
        {value}
        {unit && <span className="tile__unit">{unit}</span>}
      </div>
    </div>
  )
}
