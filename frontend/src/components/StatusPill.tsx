import { FUEL_STATUS_LABEL, SEVERITY_LABEL } from '../lib/format'
import type { AlertSeverity, FuelStatus } from '../types'
import { CheckIcon, ClockIcon, CriticalIcon, WarningIcon } from './Icons'

/** Estado de combustible de un vehículo. Solo se muestra cuando hay riesgo. */
export function FuelStatusPill({ status }: Readonly<{ status: FuelStatus }>) {
  if (status !== 'warning' && status !== 'critical') return null

  return (
    <span className="pill" data-tone={status}>
      {status === 'critical' ? <CriticalIcon size={14} /> : <WarningIcon size={14} />}
      {FUEL_STATUS_LABEL[status]}
    </span>
  )
}

export function SeverityPill({ severity }: Readonly<{ severity: AlertSeverity }>) {
  return (
    <span className="pill" data-tone={severity}>
      {severity === 'critical' ? <CriticalIcon size={14} /> : <WarningIcon size={14} />}
      {SEVERITY_LABEL[severity]}
    </span>
  )
}

export type AlertState = 'active' | 'pending' | 'acknowledged' | 'resolved'

const ALERT_STATE_LABEL: Record<AlertState, string> = {
  active: 'Sin reconocer',
  pending: 'Reconocida · pendiente de sincronizar',
  acknowledged: 'Reconocida',
  resolved: 'Resuelta',
}

export function AlertStatePill({ state }: Readonly<{ state: AlertState }>) {
  return (
    <span className="pill" data-tone={state === 'acknowledged' || state === 'resolved' ? 'good' : undefined}>
      {state === 'pending' && <ClockIcon size={14} />}
      {(state === 'acknowledged' || state === 'resolved') && <CheckIcon size={14} />}
      {ALERT_STATE_LABEL[state]}
    </span>
  )
}
