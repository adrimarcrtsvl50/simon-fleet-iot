import type { TelemetryPoint } from '../types'

export interface ChartPoint {
  t: number
  speedKmh: number
  fuelLiters: number
}

/**
 * Reduce una serie a como mucho `maxPoints` puntos promediando por intervalos de tiempo iguales.
 * La caché local mezcla resoluciones (histórico ya agregado por el servidor + lecturas en vivo cada
 * pocos segundos); promediar por intervalo las unifica y mantiene ligero el gráfico.
 */
export function downsample(points: TelemetryPoint[], from: number, to: number, maxPoints: number): ChartPoint[] {
  if (to <= from || maxPoints < 1) return []

  const bucketMs = Math.max(1, Math.ceil((to - from) / maxPoints))
  const buckets = new Map<number, { count: number; speed: number; fuel: number }>()

  for (const point of points) {
    if (point.t < from || point.t > to) continue

    const index = Math.min(maxPoints - 1, Math.floor((point.t - from) / bucketMs))
    const bucket = buckets.get(index) ?? { count: 0, speed: 0, fuel: 0 }
    bucket.count += 1
    bucket.speed += point.speedKmh
    bucket.fuel += point.fuelLiters
    buckets.set(index, bucket)
  }

  return [...buckets.entries()]
    .sort(([a], [b]) => a - b)
    .map(([index, bucket]) => ({
      t: from + index * bucketMs + bucketMs / 2,
      speedKmh: bucket.speed / bucket.count,
      fuelLiters: bucket.fuel / bucket.count,
    }))
}
