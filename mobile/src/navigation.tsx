import { createBottomTabNavigator } from '@react-navigation/bottom-tabs'
import { NavigationContainer } from '@react-navigation/native'
import { createNativeStackNavigator } from '@react-navigation/native-stack'
import { useMemo } from 'react'
import { Pressable, Text } from 'react-native'
import { useAuth } from './auth/AuthProvider'
import { colors } from './config'
import { AlertsScreen } from './screens/AlertsScreen'
import { FleetScreen } from './screens/FleetScreen'
import { VehicleScreen } from './screens/VehicleScreen'
import { useFleet } from './store/fleetStore'

/** Parámetros de la pila Flota → detalle. El nombre viaja en la ruta para el título, sin releer el almacén. */
export type FleetStackParams = {
  Fleet: undefined
  Vehicle: { vehicleId: string; name: string }
}

const Stack = createNativeStackNavigator<FleetStackParams>()
const Tabs = createBottomTabNavigator()

function FleetStack() {
  const { logout } = useAuth()

  return (
    <Stack.Navigator>
      <Stack.Screen
        name="Fleet"
        component={FleetScreen}
        options={{
          title: 'Flota',
          headerRight: () => (
            <Pressable onPress={() => void logout()} accessibilityRole="button" hitSlop={10}>
              <Text style={{ color: colors.accent, fontWeight: '600' }}>Salir</Text>
            </Pressable>
          ),
        }}
      />
      <Stack.Screen name="Vehicle" component={VehicleScreen} options={({ route }) => ({ title: route.params.name })} />
    </Stack.Navigator>
  )
}

export function AppNavigation() {
  const { isAdmin } = useAuth()
  const alerts = useFleet((state) => state.alerts)
  const outbox = useFleet((state) => state.outbox)

  // Alertas que piden atención: ni resueltas ni reconocidas (tampoco localmente).
  const unattended = useMemo(() => {
    const pending = new Set(outbox.map((item) => item.alertId))
    return Object.values(alerts).filter((alert) => !alert.resolvedAt && !alert.acknowledgedAt && !pending.has(alert.id))
      .length
  }, [alerts, outbox])

  return (
    <NavigationContainer>
      <Tabs.Navigator screenOptions={{ tabBarActiveTintColor: colors.accent, tabBarIconStyle: { display: 'none' }, tabBarLabelStyle: { fontSize: 14 } }}>
        <Tabs.Screen name="FleetTab" component={FleetStack} options={{ title: 'Flota', headerShown: false }} />
        {/* La pestaña solo existe para administradores; la API también lo impide. */}
        {isAdmin && (
          <Tabs.Screen
            name="Alerts"
            component={AlertsScreen}
            options={{ title: 'Alertas', tabBarBadge: unattended > 0 ? unattended : undefined }}
          />
        )}
      </Tabs.Navigator>
    </NavigationContainer>
  )
}
