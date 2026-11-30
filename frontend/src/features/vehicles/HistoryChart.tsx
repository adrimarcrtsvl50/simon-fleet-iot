import { Area, AreaChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { ChartPoint } from '../../lib/downsample'
import { formatDecimal, formatTime, formatTimeWithSeconds } from '../../lib/format'

interface HistoryChartProps {
  title: string
  subtitle: string
  unit: string
  /** Variable CSS con el color de la serie, p. ej. `var(--series-speed)`. */
  color: string
  points: ChartPoint[]
  valueKey: 'speedKmh' | 'fuelLiters'
  from: number
  to: number
  /** Tope fijo del eje Y (p. ej. la capacidad del tanque). Por defecto se ajusta a los datos. */
  yMax?: number
}

const AXIS_TICK = { fill: 'var(--muted)', fontSize: 12 }

/**
 * Gráfico de una sola serie: sin leyenda (el título ya dice qué se muestra), eje Y desde cero,
 * rejilla discreta y un cursor con el valor exacto al pasar el ratón.
 */
export function HistoryChart({
  title,
  subtitle,
  unit,
  color,
  points,
  valueKey,
  from,
  to,
  yMax,
}: Readonly<HistoryChartProps>) {
  return (
    <section className="chart" aria-label={title}>
      <h3 className="chart__title">
        <span className="chart__key" style={{ background: color }} aria-hidden="true" />
        {title}
      </h3>
      <p className="chart__subtitle">{subtitle}</p>

      {points.length < 2 ? (
        <div className="chart__empty">No hay datos guardados para este periodo.</div>
      ) : (
        <ResponsiveContainer width="100%" height={180}>
          <AreaChart data={points} margin={{ top: 6, right: 12, bottom: 0, left: 0 }}>
            <CartesianGrid vertical={false} stroke="var(--hairline)" />
            <XAxis
              dataKey="t"
              type="number"
              scale="time"
              domain={[from, to]}
              tickFormatter={(value: number) => formatTime(value)}
              tick={AXIS_TICK}
              tickLine={false}
              stroke="var(--axis)"
              minTickGap={48}
            />
            <YAxis
              width={46}
              domain={[0, yMax ?? 'auto']}
              tick={AXIS_TICK}
              tickLine={false}
              axisLine={false}
              tickFormatter={(value: number) => String(Math.round(value))}
            />
            <Tooltip
              cursor={{ stroke: 'var(--axis)', strokeWidth: 1 }}
              isAnimationActive={false}
              content={({ active, payload }) => {
                const point = active ? (payload?.[0]?.payload as ChartPoint | undefined) : undefined
                if (!point) return null
                return (
                  <div className="chart-tooltip">
                    <div className="muted">{formatTimeWithSeconds(point.t)}</div>
                    <div className="chart-tooltip__value">
                      {formatDecimal(point[valueKey])} {unit}
                    </div>
                  </div>
                )
              }}
            />
            <Area
              type="linear"
              dataKey={valueKey}
              stroke={color}
              strokeWidth={2}
              strokeLinejoin="round"
              strokeLinecap="round"
              fill={color}
              fillOpacity={0.1}
              dot={false}
              activeDot={{ r: 4, stroke: 'var(--surface)', strokeWidth: 2 }}
              isAnimationActive={false}
            />
          </AreaChart>
        </ResponsiveContainer>
      )}
    </section>
  )
}
