import type { NativeStackScreenProps } from '@react-navigation/native-stack'
import { useMemo } from 'react'
import { FlatList, Pressable, StyleSheet, Text, View } from 'react-native'
import MapView, { Marker } from 'react-native-maps'
import { ConnectionBar, FuelMeter, FuelStatusPill, useNow } from '../components/ui'
import { colors, MAP_INITIAL_REGION } from '../config'
import { formatAgo, formatAutonomy, formatDecimal, formatInteger } from '../lib/format'
import type { FleetStackParams } from '../navigation'
import { useFleet } from '../store/fleetStore'
import type { Vehicle } from '../types'

type Props = NativeStackScreenProps<FleetStackParams, 'Fleet'>

const PIN_COLOR = { warning: colors.warning, critical: colors.critical } as const

/** Mapa en vivo y lista de vehículos. Los datos se leen siempre del almacén local, haya o no conexión. */
export function FleetScreen({ navigation }: Readonly<Props>) {
  const stored = useFleet((state) => state.vehicles)
  const vehicles = useMemo(
    () => Object.values(stored).sort((a, b) => a.name.localeCompare(b.name, 'es')),
    [stored],
  )
  const now = useNow(5000)
  const open = (vehicle: Vehicle) => navigation.navigate('Vehicle', { vehicleId: vehicle.id, name: vehicle.name })

  return (
    <View style={styles.screen}>
      <ConnectionBar />

      <MapView style={styles.map} initialRegion={MAP_INITIAL_REGION} accessibilityLabel="Mapa de la flota en vivo">
        {vehicles.map((vehicle) => {
          const reading = vehicle.lastReading
          if (!reading) return null

          const status = vehicle.prediction?.status
          const atRisk = status === 'warning' || status === 'critical'
          const fuelLevel = status === 'critical' ? 'crítico' : 'bajo'
          return (
            <Marker
              key={vehicle.id}
              coordinate={{ latitude: reading.latitude, longitude: reading.longitude }}
              title={vehicle.name}
              // El riesgo va en color y también en el texto del marcador.
              description={atRisk ? `Combustible ${fuelLevel} · ${vehicle.plate}` : vehicle.plate}
              pinColor={atRisk ? PIN_COLOR[status] : colors.accent}
              onCalloutPress={() => open(vehicle)}
            />
          )
        })}
      </MapView>

      <FlatList
        style={styles.list}
        data={vehicles}
        keyExtractor={(vehicle) => vehicle.id}
        renderItem={({ item }) => <VehicleRow vehicle={item} now={now} onPress={() => open(item)} />}
        ListEmptyComponent={
          <Text style={styles.empty}>Todavía no hay vehículos guardados. Aparecerán en cuanto haya conexión.</Text>
        }
      />
    </View>
  )
}

function VehicleRow({ vehicle, now, onPress }: Readonly<{ vehicle: Vehicle; now: number; onPress: () => void }>) {
  const reading = vehicle.lastReading
  const prediction = vehicle.prediction
  const fuelPercent = reading ? (reading.fuelLiters / vehicle.tankCapacityLiters) * 100 : 0

  return (
    <Pressable style={styles.row} onPress={onPress} accessibilityRole="button" accessibilityLabel={`Ver ${vehicle.name}`}>
      <View style={styles.rowTop}>
        <Text style={styles.name}>{vehicle.name}</Text>
        {prediction && <FuelStatusPill status={prediction.status} />}
      </View>
      <Text style={styles.meta}>
        {vehicle.plate} · {vehicle.deviceId}
      </Text>

      {reading ? (
        <>
          <View style={styles.rowTop}>
            <Text style={styles.value}>
              {formatDecimal(reading.fuelLiters)} L · {formatInteger(fuelPercent)} %
            </Text>
            <Text style={styles.value}>{formatInteger(reading.speedKmh)} km/h</Text>
          </View>
          <FuelMeter percent={fuelPercent} status={prediction?.status} />
          <View style={styles.rowTop}>
            <Text style={styles.small}>{prediction ? `Autonomía: ${formatAutonomy(prediction.autonomyHours)}` : ''}</Text>
            <Text style={styles.small}>{formatAgo(new Date(reading.recordedAt).getTime(), now)}</Text>
          </View>
        </>
      ) : (
        <Text style={styles.small}>Sin lecturas todavía</Text>
      )}
    </Pressable>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.page },
  map: { height: '42%' },
  list: { flex: 1 },
  row: {
    marginHorizontal: 12,
    marginTop: 10,
    padding: 12,
    borderRadius: 10,
    backgroundColor: colors.surface,
    borderWidth: StyleSheet.hairlineWidth,
    borderColor: colors.hairline,
  },
  rowTop: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginTop: 4 },
  name: { fontSize: 16, fontWeight: '600', color: colors.text },
  meta: { color: colors.text2, fontSize: 13, marginTop: 2 },
  value: { color: colors.text, fontSize: 14, marginTop: 4 },
  small: { color: colors.muted, fontSize: 12, marginTop: 4 },
  empty: { padding: 24, textAlign: 'center', color: colors.text2 },
})
