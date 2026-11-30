import { useState } from 'react'
import { ActivityIndicator, KeyboardAvoidingView, Platform, Pressable, StyleSheet, Text, TextInput, View } from 'react-native'
import { ApiError, LocalNetworkBlockedError, NetworkError } from '../api/client'
import { useAuth } from '../auth/AuthProvider'
import { API_URL, colors } from '../config'

function describe(error: unknown): string {
  if (error instanceof LocalNetworkBlockedError) {
    return `Android no deja a la app llegar al servidor (${API_URL}) porque está en tu red local. Activa el permiso «Dispositivos cercanos» de la app en los ajustes de Android y vuelve a intentarlo.`
  }
  if (error instanceof NetworkError) {
    return `No hay conexión con el servidor (${API_URL}). Para iniciar sesión necesitas estar en línea.`
  }
  if (error instanceof ApiError) {
    if (error.status === 401) return 'Correo o contraseña incorrectos.'
    if (error.status === 429) return 'Demasiados intentos. Espera un minuto y vuelve a probar.'
  }
  return 'No se pudo iniciar sesión. Inténtalo de nuevo.'
}

export function LoginScreen() {
  const { login, sessionExpired } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)

  const submit = async () => {
    if (!email || !password || submitting) return
    setError(null)
    setSubmitting(true)
    try {
      await login(email.trim(), password)
    } catch (loginError) {
      setError(describe(loginError))
      setSubmitting(false)
    }
  }

  return (
    <KeyboardAvoidingView style={styles.screen} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
      <View style={styles.card}>
        <Text style={styles.brand}>Simon Fleet</Text>
        <Text style={styles.title}>Monitoreo de flota</Text>
        <Text style={styles.muted}>Inicia sesión para ver los vehículos en vivo.</Text>

        {sessionExpired && !error && (
          <Text style={styles.notice}>Tu sesión expiró. Vuelve a iniciar sesión; los cambios pendientes se conservan.</Text>
        )}
        {error && (
          <Text style={[styles.notice, styles.noticeError]} accessibilityRole="alert">
            {error}
          </Text>
        )}

        <Text style={styles.label}>Correo</Text>
        <TextInput
          style={styles.input}
          value={email}
          onChangeText={setEmail}
          autoCapitalize="none"
          autoComplete="email"
          keyboardType="email-address"
          accessibilityLabel="Correo"
        />

        <Text style={styles.label}>Contraseña</Text>
        <TextInput
          style={styles.input}
          value={password}
          onChangeText={setPassword}
          secureTextEntry
          autoComplete="current-password"
          onSubmitEditing={submit}
          accessibilityLabel="Contraseña"
        />

        <Pressable style={[styles.button, submitting && styles.buttonDisabled]} onPress={submit} disabled={submitting} accessibilityRole="button">
          {submitting ? <ActivityIndicator color="#ffffff" /> : <Text style={styles.buttonText}>Iniciar sesión</Text>}
        </Pressable>
        <Text style={styles.hint}>Los usuarios de demostración están en SETUP.md.</Text>
      </View>
    </KeyboardAvoidingView>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, justifyContent: 'center', padding: 20, backgroundColor: colors.page },
  card: {
    padding: 24,
    borderRadius: 14,
    backgroundColor: colors.surface,
    borderWidth: StyleSheet.hairlineWidth,
    borderColor: colors.hairline,
  },
  brand: { fontSize: 16, fontWeight: '700', color: colors.accent },
  title: { fontSize: 22, fontWeight: '700', color: colors.text, marginTop: 10 },
  muted: { color: colors.text2, marginTop: 2 },
  label: { fontWeight: '600', color: colors.text, marginTop: 16, marginBottom: 5 },
  input: {
    minHeight: 44,
    paddingHorizontal: 12,
    borderWidth: 1,
    borderColor: '#c3c2b7',
    borderRadius: 6,
    backgroundColor: colors.surface,
    color: colors.text,
  },
  notice: { marginTop: 14, padding: 10, borderRadius: 6, backgroundColor: colors.surface2, color: colors.text },
  noticeError: { backgroundColor: colors.criticalWash },
  button: {
    minHeight: 46,
    marginTop: 22,
    borderRadius: 6,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: colors.accent,
  },
  buttonDisabled: { opacity: 0.6 },
  buttonText: { color: '#ffffff', fontWeight: '600', fontSize: 16 },
  hint: { marginTop: 14, textAlign: 'center', color: colors.muted, fontSize: 13 },
})
