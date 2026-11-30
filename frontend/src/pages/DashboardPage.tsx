import { useLiveQuery } from 'dexie-react-hooks'
import { lazy, Suspense, useMemo } from 'react'
import { useSearchParams } from 'react-router'
import { db } from '../db/fleetDb'
import { FleetMap } from '../features/map/FleetMap'
import { VehicleList } from '../features/vehicles/VehicleList'

// El detalle arrastra la librería de gráficos: se descarga aparte, solo al abrir un vehículo.
const VehicleDetail = lazy(() =>
  import('../features/vehicles/VehicleDetail').then((module) => ({ default: module.VehicleDetail })),
)
import { useNow } from '../lib/hooks'
import { connectionLevel, useConnection } from '../sync/connectionStore'

const SELECTED_PARAM = 'vehiculo'

export function DashboardPage() {
  // Lo que se pinta sale siempre de IndexedDB: la consulta se reevalúa sola cuando cambian los datos.
  const stored = useLiveQuery(() => db.vehicles.toArray(), [], [])
  const vehicles = useMemo(() => [...stored].sort((a, b) => a.name.localeCompare(b.name, 'es')), [stored])

  const [searchParams, setSearchParams] = useSearchParams()
  const selectedId = searchParams.get(SELECTED_PARAM)
  const selected = vehicles.find((vehicle) => vehicle.id === selectedId) ?? null

  const now = useNow(5000)
  const online = connectionLevel(useConnection()) === 'online'

  const select = (vehicleId: string) =>
    setSearchParams(vehicleId === selectedId ? {} : { [SELECTED_PARAM]: vehicleId }, { replace: true })

  return (
    <div className="dashboard">
      <aside className="sidebar">
        <div className="sidebar__header">
          <h2>Vehículos ({vehicles.length})</h2>
          <p className="muted">Selecciona uno para ver su histórico.</p>
        </div>
        <VehicleList vehicles={vehicles} selectedId={selectedId} now={now} onSelect={select} />
      </aside>

      <div className="content">
        <div className="map-wrap">
          <FleetMap vehicles={vehicles} selectedId={selectedId} onSelect={select} />
          {!online && <div className="map-note">Posiciones guardadas · el mapa base puede no cargar sin conexión</div>}
        </div>
        {selected && (
          <Suspense fallback={<div className="empty">Cargando detalle…</div>}>
            <VehicleDetail key={selected.id} vehicle={selected} />
          </Suspense>
        )}
      </div>
    </div>
  )
}
