import type { NativeStackScreenProps } from '@react-navigation/native-stack'
import { useEffect, useMemo, useState } from 'react'
import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native'
import { LineChart } from '../components/LineChart'
import { ConnectionBar, FuelStatusPill, useNow } from '../components/ui'
import { colors } from '../config'
import { downsample } from '../lib/downsample'
import { formatAutonomy, formatDecimal, formatInteger } from '../lib/format'
import type { FleetStackParams } from '../navigation'
import { useFleet } from '../store/fleetStore'
import { syncHistory } from '../sync/fleetSync'

type Props = NativeStackScreenProps<FleetStackParams, 'Vehicle'>

const RANGES = [
  { label: '1 h', description: 'la última hora', ms: 60 * 60 * 1000 },
  { label: '6 h', description: 'las últimas 6 horas', ms: 6 * 60 * 60 * 1000 },
  { label: '24 h', description: 'las últimas 24 horas', ms: 24 * 60 * 60 * 1000 },
] as const

const CHART_MAX_POINTS = 120

/**
 * Detalle de un vehículo. Igual que en la web: los gráficos leen el almacén local y, con el
 * WebSocket abierto, piden el rango al API para fusionarlo. Sin red se queda lo último guardado.
 */
export function VehicleScreen({ route }: Readonly<Props>) {
  const { vehicleId } = route.params
  const vehicle = useFleet((state) => state.vehicles[vehicleId])
  const stored = useFleet((state) => state.telemetry[vehicleId])
  const realtime = useFleet((state) => state.realtime)
  const [rangeIndex, setRangeIndex] = useState(0)
  const range = RANGES[rangeIndex]

  // La ventana avanza cada 15 s para que el gráfico «camine» con las lecturas en vivo.
  const to = useNow(15_000)
  const from = to - range.ms

  // Con conexión se trae el histórico del servidor; sin ella el gráfico usa lo guardado.
  useEffect(() => {
    if (realtime === 'open') void syncHistory(vehicleId, range.ms).catch(() => {})
  }, [vehicleId, range.ms, realtime])

  const points = useMemo(() => downsample(stored ?? [], from, to, CHART_MAX_POINTS), [stored, from, to])

  if (!vehicle) {
    return (
      <View style={styles.screen}>
        <Text style={styles.missing}>Este vehículo ya no está disponible.</Text>
      </View>
    )
  }

  const reading = vehicle.lastReading
  const prediction = vehicle.prediction

  return (
    <View style={styles.screen}>
      <ConnectionBar />
      <ScrollView contentContainerStyle={styles.content}>
        <View style={styles.header}>
          <View>
            <Text style={styles.meta}>{vehicle.plate}</Text>
            <Text style={styles.meta}>{vehicle.deviceId}</Text>
          </View>
          {prediction && <FuelStatusPill status={prediction.status} />}
        </View>

        {reading && (
          <View style={styles.tiles}>
            <Tile label="Velocidad" value={formatInteger(reading.speedKmh)} unit="km/h" />
            <Tile label="Combustible" value={formatDecimal(reading.fuelLiters)} unit={`L de ${formatInteger(vehicle.tankCapacityLiters)}`} />
            <Tile label="Temperatura" value={formatInteger(reading.temperatureC)} unit="°C" />
            {prediction && <Tile label="Autonomía estimada" value={formatAutonomy(prediction.autonomyHours)} />}
          </View>
        )}

        <View style={styles.segmented} accessibilityRole="tablist">
          {RANGES.map((option, index) => (
            <Pressable
              key={option.label}
              style={[styles.segment, index === rangeIndex && styles.segmentActive]}
              onPress={() => setRangeIndex(index)}
              accessibilityRole="tab"
              accessibilityState={{ selected: index === rangeIndex }}
            >
              <Text style={[styles.segmentText, index === rangeIndex && styles.segmentTextActive]}>{option.label}</Text>
            </Pressable>
          ))}
        </View>

        <LineChart
          title="Velocidad"
          subtitle={`km/h durante ${range.description}`}
          color={colors.seriesSpeed}
          points={points.map((point) => ({ t: point.t, value: point.speedKmh }))}
          from={from}
          to={to}
        />
        <LineChart
          title="Combustible"
          subtitle={`Litros en el tanque durante ${range.description}`}
          color={colors.seriesFuel}
          points={points.map((point) => ({ t: point.t, value: point.fuelLiters }))}
          from={from}
          to={to}
          yMax={vehicle.tankCapacityLiters}
        />
      </ScrollView>
    </View>
  )
}

function Tile({ label, value, unit }: Readonly<{ label: string; value: string; unit?: string }>) {
  return (
    <View style={styles.tile}>
      <Text style={styles.tileLabel}>{label}</Text>
      <Text style={styles.tileValue}>
        {value}
        {unit ? <Text style={styles.tileUnit}> {unit}</Text> : null}
      </Text>
    </View>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.page },
  content: { padding: 12, gap: 12 },
  header: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start' },
  meta: { color: colors.text2 },
  missing: { padding: 24, textAlign: 'center', color: colors.text2 },
  tiles: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  tile: {
    flexGrow: 1,
    flexBasis: '45%',
    padding: 12,
    borderRadius: 10,
    backgroundColor: colors.surface,
    borderWidth: StyleSheet.hairlineWidth,
    borderColor: colors.hairline,
  },
  tileLabel: { color: colors.text2, fontSize: 12 },
  tileValue: { color: colors.text, fontSize: 20, fontWeight: '600', marginTop: 2 },
  tileUnit: { color: colors.text2, fontSize: 13, fontWeight: '400' },
  segmented: { flexDirection: 'row', alignSelf: 'flex-start', padding: 2, borderRadius: 8, backgroundColor: colors.surface2 },
  segment: { minWidth: 56, paddingVertical: 6, paddingHorizontal: 12, borderRadius: 6, alignItems: 'center' },
  segmentActive: { backgroundColor: colors.surface },
  segmentText: { color: colors.text2 },
  segmentTextActive: { color: colors.text, fontWeight: '600' },
})
