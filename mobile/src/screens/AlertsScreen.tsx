import { useMemo } from 'react'
import { FlatList, Pressable, StyleSheet, Text, View } from 'react-native'
import { ConnectionBar, Pill, SeverityPill } from '../components/ui'
import { colors } from '../config'
import { formatDateTime } from '../lib/format'
import { useFleet } from '../store/fleetStore'
import { acknowledgeAlert } from '../sync/fleetSync'
import type { Alert } from '../types'

type AlertState = 'active' | 'pending' | 'acknowledged' | 'resolved'

const STATE_LABEL: Record<AlertState, string> = {
  active: 'Sin reconocer',
  pending: 'Reconocida · pendiente de sincronizar',
  acknowledged: 'Reconocida',
  resolved: 'Resuelta',
}

/**
 * Alertas predictivas. La pestaña solo existe para administradores y, además, el servidor nunca
 * envía alertas a otros roles (ni por REST, ni por WebSocket, ni por push).
 */
export function AlertsScreen() {
  const stored = useFleet((state) => state.alerts)
  const outbox = useFleet((state) => state.outbox)

  const alerts = useMemo(
    () => Object.values(stored).sort((a, b) => b.updatedAt.localeCompare(a.updatedAt)),
    [stored],
  )
  const pending = useMemo(() => new Set(outbox.map((item) => item.alertId)), [outbox])

  const stateOf = (alert: Alert): AlertState => {
    if (alert.resolvedAt) return 'resolved'
    if (alert.acknowledgedAt) return 'acknowledged'
    return pending.has(alert.id) ? 'pending' : 'active'
  }

  return (
    <View style={styles.screen}>
      <ConnectionBar />
      <FlatList
        data={alerts}
        keyExtractor={(alert) => alert.id}
        contentContainerStyle={styles.list}
        renderItem={({ item }) => <AlertCard alert={item} state={stateOf(item)} />}
        ListEmptyComponent={
          <Text style={styles.empty}>No hay alertas. Toda la flota tiene más de una hora de autonomía.</Text>
        }
      />
    </View>
  )
}

/** Color del borde: apagado si ya se resolvió; si no, según la gravedad. */
function accentColor(alert: Alert, state: AlertState): string {
  if (state === 'resolved') return colors.hairline
  return alert.severity === 'critical' ? colors.critical : colors.warning
}

function AlertCard({ alert, state }: Readonly<{ alert: Alert; state: AlertState }>) {
  const accent = accentColor(alert, state)

  return (
    <View style={[styles.card, { borderLeftColor: accent }, state === 'resolved' && styles.cardResolved]}>
      <View style={styles.head}>
        <SeverityPill severity={alert.severity} />
        <Text style={styles.vehicle}>{alert.vehicleName}</Text>
      </View>
      <Text style={styles.meta}>
        {alert.plate} · {alert.deviceId}
      </Text>
      <Text style={styles.message}>{alert.message}</Text>
      <Text style={styles.meta}>Detectada: {formatDateTime(alert.createdAt)}</Text>

      <View style={styles.footer}>
        <Pill tone={state === 'acknowledged' || state === 'resolved' ? 'good' : undefined} text={STATE_LABEL[state]} />
        {state === 'active' && (
          // Funciona también sin conexión: queda en la cola y se envía al reconectar.
          <Pressable style={styles.button} onPress={() => void acknowledgeAlert(alert.id)} accessibilityRole="button">
            <Text style={styles.buttonText}>Reconocer</Text>
          </Pressable>
        )}
      </View>
    </View>
  )
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.page },
  list: { padding: 12, gap: 10 },
  empty: { padding: 24, textAlign: 'center', color: colors.text2 },
  card: {
    padding: 14,
    borderRadius: 10,
    borderLeftWidth: 4,
    backgroundColor: colors.surface,
    borderWidth: StyleSheet.hairlineWidth,
    borderColor: colors.hairline,
  },
  cardResolved: { opacity: 0.7 },
  head: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  vehicle: { fontSize: 16, fontWeight: '600', color: colors.text },
  meta: { color: colors.text2, fontSize: 13, marginTop: 4 },
  message: { color: colors.text, marginTop: 6 },
  footer: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginTop: 10, gap: 8 },
  button: {
    paddingHorizontal: 14,
    paddingVertical: 8,
    borderRadius: 6,
    borderWidth: 1,
    borderColor: colors.accent,
  },
  buttonText: { color: colors.accent, fontWeight: '600' },
})
