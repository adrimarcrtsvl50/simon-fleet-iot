import { StatusBar } from 'expo-status-bar'
import { ActivityIndicator, View } from 'react-native'
import { SafeAreaProvider } from 'react-native-safe-area-context'
import { AuthProvider, useAuth } from './src/auth/AuthProvider'
import { colors } from './src/config'
import { AppNavigation } from './src/navigation'
import { LoginScreen } from './src/screens/LoginScreen'
import { SyncProvider } from './src/sync/SyncProvider'

/**
 * Entrada de la app móvil. Mismo esquema que la web:
 * AuthProvider lee la sesión de disco, SyncProvider actualiza el almacén local,
 * y Root elige login o la navegación cuando esa lectura ya terminó.
 */
function Root() {
  const { ready, session } = useAuth()

  // Mientras se leen del dispositivo la sesión y la caché guardadas.
  if (!ready) {
    return (
      <View style={{ flex: 1, alignItems: 'center', justifyContent: 'center', backgroundColor: colors.page }}>
        <ActivityIndicator color={colors.accent} />
      </View>
    )
  }

  return session ? <AppNavigation /> : <LoginScreen />
}

export default function App() {
  return (
    <SafeAreaProvider>
      <AuthProvider>
        <SyncProvider>
          <Root />
        </SyncProvider>
      </AuthProvider>
      <StatusBar style="dark" />
    </SafeAreaProvider>
  )
}
