import { useEffect, useState } from 'react'
import { StyleSheet, Text, View } from 'react-native'
import { colors } from '../config'
import { FUEL_STATUS_LABEL, formatAgo, SEVERITY_LABEL } from '../lib/format'
import { useFleet } from '../store/fleetStore'
import type { AlertSeverity, FuelStatus } from '../types'

/** Hora actual que se refresca sola; sirve para textos como «hace 12 s». */
export function useNow(intervalMs: number): number {
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), intervalMs)
    return () => clearInterval(timer)
  }, [intervalMs])

  return now
}

/** Sin red del dispositivo no hay nada que hacer; con red, depende de si el WebSocket está abierto. */
function connectionLevel(online: boolean, realtimeOpen: boolean): 'online' | 'reconnecting' | 'offline' {
  if (!online) return 'offline'
  return realtimeOpen ? 'online' : 'reconnecting'
}

/** Franja con el estado de conexión, la antigüedad de los datos y los cambios sin enviar. */
export function ConnectionBar() {
  const online = useFleet((state) => state.online)
  const realtime = useFleet((state) => state.realtime)
  const lastSyncAt = useFleet((state) => state.lastSyncAt)
  const pending = useFleet((state) => state.outbox).length
  const now = useNow(5000)

  const level = connectionLevel(online, realtime === 'open')
  const label = { online: 'En línea', reconnecting: 'Reconectando…', offline: 'Sin conexión' }[level]
  const dot = { online: colors.good, reconnecting: colors.warning, offline: colors.critical }[level]

  const pendingLabel = pending === 1 ? 'cambio pendiente' : 'cambios pendientes'
  const details = [
    lastSyncAt ? `datos de ${formatAgo(lastSyncAt, now)}` : 'sin datos todavía',
    pending > 0 ? `${pending} ${pendingLabel}` : null,
  ].filter(Boolean)

  return (
    <View
      style={[styles.bar, level !== 'online' && styles.barOffline]}
      accessibilityRole="summary"
      accessibilityLabel={`${label}, ${details.join(', ')}`}
    >
      <View style={[styles.dot, { backgroundColor: dot }]} />
      <Text style={styles.barLabel}>{label}</Text>
      <Text style={styles.barDetails} numberOfLines={1}>
        {details.join(' · ')}
      </Text>
    </View>
  )
}

/** Etiqueta de estado: siempre símbolo + texto, nunca solo color. */
export function Pill({ tone, text }: Readonly<{ tone?: 'warning' | 'critical' | 'good'; text: string }>) {
  const symbol = { warning: '▲ ', critical: '⬣ ', good: '✓ ' }[tone ?? 'good']
  const background = { warning: colors.warningWash, critical: colors.criticalWash, good: colors.surface2 }
  return (
    <View style={[styles.pill, { backgroundColor: tone ? background[tone] : colors.surface2 }]}>
      <Text style={styles.pillText}>
        {tone ? symbol : ''}
        {text}
      </Text>
    </View>
  )
}

export function FuelStatusPill({ status }: Readonly<{ status: FuelStatus }>) {
  if (status !== 'warning' && status !== 'critical') return null
  return <Pill tone={status} text={FUEL_STATUS_LABEL[status]} />
}

export function SeverityPill({ severity }: Readonly<{ severity: AlertSeverity }>) {
  return <Pill tone={severity} text={SEVERITY_LABEL[severity]} />
}

function meterColors(status?: FuelStatus): { fill: string; track: string } {
  if (status === 'critical') return { fill: colors.critical, track: colors.criticalWash }
  if (status === 'warning') return { fill: colors.warning, track: colors.warningWash }
  return { fill: colors.accent, track: colors.accentWash }
}

/** Barra de nivel de combustible. */
export function FuelMeter({ percent, status }: Readonly<{ percent: number; status?: FuelStatus }>) {
  const { fill, track } = meterColors(status)

  return (
    <View
      style={[styles.meter, { backgroundColor: track }]}
      accessibilityRole="progressbar"
      accessibilityLabel="Nivel de combustible"
      accessibilityValue={{ min: 0, max: 100, now: Math.round(percent) }}
    >
      <View style={[styles.meterFill, { width: `${Math.max(0, Math.min(100, percent))}%`, backgroundColor: fill }]} />
    </View>
  )
}

const styles = StyleSheet.create({
  bar: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
    paddingHorizontal: 16,
    paddingVertical: 8,
    backgroundColor: colors.surface,
    borderBottomWidth: StyleSheet.hairlineWidth,
    borderBottomColor: colors.hairline,
  },
  barOffline: { backgroundColor: colors.warningWash },
  dot: { width: 10, height: 10, borderRadius: 5 },
  barLabel: { fontWeight: '600', color: colors.text },
  barDetails: { flex: 1, color: colors.text2, fontSize: 13 },
  pill: { alignSelf: 'flex-start', paddingHorizontal: 9, paddingVertical: 3, borderRadius: 999 },
  pillText: { fontSize: 12, fontWeight: '600', color: colors.text },
  meter: { height: 8, borderRadius: 4, overflow: 'hidden', marginTop: 6 },
  meterFill: { height: '100%', borderRadius: 4 },
})
