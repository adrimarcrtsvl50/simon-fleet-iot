import type { AlertSeverity, FuelStatus } from '../types'

const timeFormat = new Intl.DateTimeFormat('es-CO', { hour: '2-digit', minute: '2-digit' })
const timeWithSecondsFormat = new Intl.DateTimeFormat('es-CO', {
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
})
const dateTimeFormat = new Intl.DateTimeFormat('es-CO', {
  day: '2-digit',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
})
const oneDecimal = new Intl.NumberFormat('es-CO', { minimumFractionDigits: 1, maximumFractionDigits: 1 })
const integer = new Intl.NumberFormat('es-CO', { maximumFractionDigits: 0 })

/** Un instante como milisegundos, texto ISO o `Date`. */
type DateInput = number | string | Date

export const formatTime = (value: DateInput): string => timeFormat.format(new Date(value))
export const formatTimeWithSeconds = (value: DateInput): string => timeWithSecondsFormat.format(new Date(value))
export const formatDateTime = (value: DateInput): string => dateTimeFormat.format(new Date(value))
export const formatDecimal = (value: number): string => oneDecimal.format(value)
export const formatInteger = (value: number): string => integer.format(value)

/** «hace 5 s», «hace 3 min», «hace 2 h». */
export function formatAgo(timestamp: number, now: number = Date.now()): string {
  const seconds = Math.max(0, Math.round((now - timestamp) / 1000))
  if (seconds < 60) return `hace ${seconds} s`

  const minutes = Math.round(seconds / 60)
  if (minutes < 60) return `hace ${minutes} min`

  const hours = Math.round(minutes / 60)
  return hours < 24 ? `hace ${hours} h` : `hace ${Math.round(hours / 24)} d`
}

/** 1.5 → «1 h 30 min»; 0.75 → «45 min». */
export function formatAutonomy(hours: number | null | undefined): string {
  if (hours == null) return '—'

  const totalMinutes = Math.round(hours * 60)
  if (totalMinutes < 60) return `${totalMinutes} min`

  const wholeHours = Math.floor(totalMinutes / 60)
  const minutes = totalMinutes % 60
  return minutes === 0 ? `${wholeHours} h` : `${wholeHours} h ${minutes} min`
}

export const FUEL_STATUS_LABEL: Record<FuelStatus, string> = {
  insufficientData: 'Sin datos suficientes',
  idle: 'Detenido',
  normal: 'Normal',
  warning: 'Combustible bajo',
  critical: 'Combustible crítico',
}

export const SEVERITY_LABEL: Record<AlertSeverity, string> = {
  warning: 'Advertencia',
  critical: 'Crítica',
}
