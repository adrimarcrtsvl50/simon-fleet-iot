import { LngLatBounds, Map as MapLibreMap, Marker, NavigationControl, setWorkerUrl } from 'maplibre-gl'
import 'maplibre-gl/dist/maplibre-gl.css'
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url'
import { useEffect, useRef } from 'react'
import { MAP_INITIAL_CENTER, MAP_STYLE_DARK, MAP_STYLE_LIGHT } from '../../config'
import type { Vehicle } from '../../types'

// MapLibre procesa las teselas en un Web Worker. Al empaquetar con Vite hay que decirle dónde queda
// ese archivo: `?url` lo publica como recurso estático y devuelve su dirección final.
setWorkerUrl(workerUrl)

interface FleetMapProps {
  vehicles: Vehicle[]
  selectedId: string | null
  onSelect: (vehicleId: string) => void
}

interface MarkerEntry {
  marker: Marker
  element: HTMLButtonElement
  dot: HTMLSpanElement
  label: HTMLSpanElement
}

/**
 * Mapa en vivo. MapLibre gestiona su propio DOM, así que React solo monta el contenedor y este
 * componente sincroniza los marcadores a mano cada vez que cambia la flota.
 */
export function FleetMap({ vehicles, selectedId, onSelect }: Readonly<FleetMapProps>) {
  const containerRef = useRef<HTMLDivElement>(null)
  const mapRef = useRef<MapLibreMap | null>(null)
  const markersRef = useRef(new Map<string, MarkerEntry>())
  const hasFittedRef = useRef(false)
  const onSelectRef = useRef(onSelect)

  // Los marcadores se crean una vez; así su clic usa siempre la función `onSelect` más reciente.
  useEffect(() => {
    onSelectRef.current = onSelect
  }, [onSelect])

  useEffect(() => {
    const container = containerRef.current
    if (!container) return

    const prefersDark = window.matchMedia('(prefers-color-scheme: dark)').matches
    const map = new MapLibreMap({
      container,
      style: prefersDark ? MAP_STYLE_DARK : MAP_STYLE_LIGHT,
      center: MAP_INITIAL_CENTER,
      zoom: 11,
    })
    map.addControl(new NavigationControl({ showCompass: false }), 'top-right')
    mapRef.current = map

    const markers = markersRef.current
    return () => {
      markers.clear()
      hasFittedRef.current = false
      mapRef.current = null
      map.remove()
    }
  }, [])

  // Sincroniza marcadores: crea los nuevos, mueve los existentes y quita los que ya no están.
  useEffect(() => {
    const map = mapRef.current
    if (!map) return

    const markers = markersRef.current
    const located = vehicles.filter((vehicle) => vehicle.lastReading)

    for (const vehicle of located) {
      let entry = markers.get(vehicle.id)
      if (entry) {
        entry.marker.setLngLat(positionOf(vehicle))
      } else {
        entry = createMarker(() => onSelectRef.current(vehicle.id))
        entry.marker.setLngLat(positionOf(vehicle)).addTo(map)
        markers.set(vehicle.id, entry)
      }
      paintMarker(entry, vehicle, vehicle.id === selectedId)
    }

    for (const [vehicleId, entry] of markers) {
      if (!located.some((vehicle) => vehicle.id === vehicleId)) {
        entry.marker.remove()
        markers.delete(vehicleId)
      }
    }

    // Encuadra la flota una sola vez; después se respeta la vista que elija el usuario.
    if (!hasFittedRef.current && located.length > 0) {
      const bounds = new LngLatBounds()
      located.forEach((vehicle) => bounds.extend(positionOf(vehicle)))
      map.fitBounds(bounds, { padding: 70, maxZoom: 13, animate: false })
      hasFittedRef.current = true
    }
  }, [vehicles, selectedId])

  // Al seleccionar un vehículo el mapa se centra en él (solo cuando cambia la selección).
  useEffect(() => {
    const entry = selectedId ? markersRef.current.get(selectedId) : undefined
    if (entry) mapRef.current?.easeTo({ center: entry.marker.getLngLat(), duration: 600 })
  }, [selectedId])

  return <div ref={containerRef} className="map" role="region" aria-label="Mapa de la flota en vivo" />
}

/** Posición `[longitud, latitud]` de un vehículo que ya reportó alguna lectura. */
function positionOf(vehicle: Vehicle): [number, number] {
  const reading = vehicle.lastReading!
  return [reading.longitude, reading.latitude]
}

/** El estado se comunica con color, símbolo y texto accesible: nunca solo con color. */
function paintMarker(entry: MarkerEntry, vehicle: Vehicle, selected: boolean): void {
  const status = vehicle.prediction?.status
  const atRisk = status === 'warning' || status === 'critical'
  const fuelLevel = status === 'critical' ? 'crítico' : 'bajo'

  entry.element.dataset.status = atRisk ? status : 'normal'
  entry.element.dataset.selected = String(selected)
  entry.dot.textContent = atRisk ? '!' : ''
  entry.label.textContent = vehicle.name
  entry.element.setAttribute('aria-label', atRisk ? `${vehicle.name}, combustible ${fuelLevel}` : vehicle.name)
}

function createMarker(onClick: () => void): MarkerEntry {
  const element = document.createElement('button')
  element.type = 'button'
  element.className = 'marker'
  element.addEventListener('click', onClick)

  const dot = document.createElement('span')
  dot.className = 'marker__dot'
  const label = document.createElement('span')
  element.append(dot, label)

  return { marker: new Marker({ element, anchor: 'left', offset: [-13, 0] }), element, dot, label }
}
