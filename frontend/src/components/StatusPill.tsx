import { FUEL_STATUS_LABEL, SEVERITY_LABEL } from '../lib/format'
import type { AlertSeverity, FuelStatus } from '../types'
import { CheckIcon, ClockIcon, CriticalIcon, WarningIcon } from './Icons'

const riskIcon = (tone: 'warning' | 'critical') =>
  tone === 'critical' ? <CriticalIcon size={14} /> : <WarningIcon size={14} />

/** Estado de combustible. Solo se muestra cuando hay riesgo. */
export function FuelStatusPill({ status }: Readonly<{ status: FuelStatus }>) {
  if (status !== 'warning' && status !== 'critical') return null
  return <span className="pill" data-tone={status}>{riskIcon(status)}{FUEL_STATUS_LABEL[status]}</span>
}

export function SeverityPill({ severity }: Readonly<{ severity: AlertSeverity }>) {
  return <span className="pill" data-tone={severity}>{riskIcon(severity)}{SEVERITY_LABEL[severity]}</span>
}

export type AlertState = 'active' | 'pending' | 'acknowledged' | 'resolved'

const ALERT_STATE_LABEL: Record<AlertState, string> = {
  active: 'Sin reconocer',
  pending: 'Reconocida · pendiente de sincronizar',
  acknowledged: 'Reconocida',
  resolved: 'Resuelta',
}

export function AlertStatePill({ state }: Readonly<{ state: AlertState }>) {
  const done = state === 'acknowledged' || state === 'resolved'
  return (
    <span className="pill" data-tone={done ? 'good' : undefined}>
      {state === 'pending' && <ClockIcon size={14} />}
      {done && <CheckIcon size={14} />}
      {ALERT_STATE_LABEL[state]}
    </span>
  )
}
