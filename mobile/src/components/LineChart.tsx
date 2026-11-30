import { useState } from 'react'
import { StyleSheet, Text, View } from 'react-native'
import Svg, { Line, Path, Text as SvgText } from 'react-native-svg'
import { colors } from '../config'
import { formatTime } from '../lib/format'

interface LineChartProps {
  title: string
  subtitle: string
  color: string
  points: { t: number; value: number }[]
  from: number
  to: number
  /** Tope fijo del eje Y (p. ej. la capacidad del tanque). Por defecto se ajusta a los datos. */
  yMax?: number
}

const HEIGHT = 170
const PADDING = { top: 8, right: 10, bottom: 22, left: 36 }
const GRID_LINES = 4

/** Alineación de las tres marcas del eje X (inicio, mitad y fin) para que no se salgan del gráfico. */
const TICK_ANCHORS = ['start', 'middle', 'end'] as const

/** Redondea el máximo hacia arriba a un número «limpio» para que las marcas del eje sean legibles. */
function niceCeil(value: number): number {
  if (value <= 0) return 1
  const magnitude = 10 ** Math.floor(Math.log10(value))
  const step = [1, 2, 4, 5, 10].find((factor) => factor * magnitude >= value) ?? 10
  return step * magnitude
}

/**
 * Gráfico de área de una sola serie, dibujado con SVG. Mismas reglas que en la web: sin leyenda
 * (el título dice qué se muestra), eje Y desde cero, rejilla discreta y línea de 2 px.
 */
export function LineChart({ title, subtitle, color, points, from, to, yMax }: Readonly<LineChartProps>) {
  const [width, setWidth] = useState(0)
  const plotWidth = Math.max(0, width - PADDING.left - PADDING.right)
  const plotHeight = HEIGHT - PADDING.top - PADDING.bottom
  const top = yMax ?? niceCeil(Math.max(...points.map((point) => point.value), 1))

  const x = (t: number) => PADDING.left + ((t - from) / (to - from)) * plotWidth
  const y = (value: number) => PADDING.top + plotHeight - (Math.min(value, top) / top) * plotHeight
  const baseline = PADDING.top + plotHeight

  const line = points.map((point, index) => `${index === 0 ? 'M' : 'L'}${x(point.t).toFixed(1)},${y(point.value).toFixed(1)}`).join(' ')
  const last = points.at(-1)
  const area =
    last && points.length > 1
      ? `${line} L${x(last.t).toFixed(1)},${baseline} L${x(points[0].t).toFixed(1)},${baseline} Z`
      : ''

  return (
    <View style={styles.card} onLayout={(event) => setWidth(event.nativeEvent.layout.width - 24)}>
      <View style={styles.titleRow}>
        <View style={[styles.key, { backgroundColor: color }]} />
        <Text style={styles.title}>{title}</Text>
      </View>
      <Text style={styles.subtitle}>{subtitle}</Text>

      {points.length < 2 || width === 0 ? (
        <View style={styles.empty}>
          <Text style={styles.emptyText}>No hay datos guardados para este periodo.</Text>
        </View>
      ) : (
        <Svg width={width} height={HEIGHT} accessibilityLabel={`${title}: ${subtitle}`}>
          {Array.from({ length: GRID_LINES + 1 }, (_, index) => {
            const value = (top / GRID_LINES) * index
            return (
              <Line
                key={`grid-${index}`}
                x1={PADDING.left}
                x2={PADDING.left + plotWidth}
                y1={y(value)}
                y2={y(value)}
                stroke={index === 0 ? colors.muted : colors.hairline}
                strokeWidth={1}
              />
            )
          })}
          {Array.from({ length: GRID_LINES + 1 }, (_, index) => {
            const value = (top / GRID_LINES) * index
            return (
              <SvgText key={`y-${index}`} x={PADDING.left - 6} y={y(value) + 4} fontSize={11} fill={colors.muted} textAnchor="end">
                {Math.round(value)}
              </SvgText>
            )
          })}
          {[from, (from + to) / 2, to].map((tick, index) => (
            <SvgText
              key={`x-${index}`}
              x={x(tick)}
              y={HEIGHT - 5}
              fontSize={11}
              fill={colors.muted}
              textAnchor={TICK_ANCHORS[index]}
            >
              {formatTime(tick)}
            </SvgText>
          ))}
          <Path d={area} fill={color} fillOpacity={0.1} />
          <Path d={line} stroke={color} strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" fill="none" />
        </Svg>
      )}
    </View>
  )
}

const styles = StyleSheet.create({
  card: {
    padding: 12,
    borderRadius: 10,
    borderWidth: StyleSheet.hairlineWidth,
    borderColor: colors.hairline,
    backgroundColor: colors.surface,
  },
  titleRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  key: { width: 14, height: 3, borderRadius: 2 },
  title: { fontSize: 15, fontWeight: '600', color: colors.text },
  subtitle: { fontSize: 12, color: colors.text2, marginBottom: 6 },
  empty: { height: HEIGHT, alignItems: 'center', justifyContent: 'center' },
  emptyText: { color: colors.muted, textAlign: 'center' },
})
