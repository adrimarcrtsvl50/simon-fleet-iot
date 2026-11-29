import { describe, expect, it } from 'vitest'
import type { TelemetryPoint } from '../types'
import { downsample } from './downsample'
import { formatAgo, formatAutonomy } from './format'

const point = (t: number, speedKmh: number, fuelLiters: number): TelemetryPoint => ({
  vehicleId: 'v',
  t,
  latitude: 0,
  longitude: 0,
  speedKmh,
  fuelLiters,
  temperatureC: 90,
})

describe('downsample', () => {
  it('promedia las lecturas que caen en el mismo intervalo', () => {
    const points = [point(0, 10, 50), point(400, 30, 48), point(1_500, 60, 40)]

    const result = downsample(points, 0, 2_000, 2)

    expect(result).toHaveLength(2)
    expect(result[0]).toMatchObject({ speedKmh: 20, fuelLiters: 49 })
    expect(result[1]).toMatchObject({ speedKmh: 60, fuelLiters: 40 })
  })

  it('nunca devuelve más puntos que el máximo pedido', () => {
    const points = Array.from({ length: 5_000 }, (_, index) => point(index * 100, index % 60, 50))

    expect(downsample(points, 0, 500_000, 240).length).toBeLessThanOrEqual(240)
  })

  it('devuelve los puntos ordenados en el tiempo aunque lleguen desordenados', () => {
    const result = downsample([point(900, 1, 1), point(100, 2, 2), point(500, 3, 3)], 0, 1_000, 10)

    expect(result.map((item) => item.t)).toEqual([...result.map((item) => item.t)].sort((a, b) => a - b))
    expect(result).toHaveLength(3)
  })

  it('ignora lo que queda fuera del rango y no inventa puntos vacíos', () => {
    const result = downsample([point(-10, 1, 1), point(5_000, 2, 2), point(500, 3, 3)], 0, 1_000, 10)

    expect(result).toHaveLength(1)
    expect(downsample([], 0, 1_000, 10)).toEqual([])
    expect(downsample([point(1, 1, 1)], 1_000, 0, 10)).toEqual([])
  })
})

describe('formato', () => {
  it('expresa la autonomía en horas y minutos', () => {
    expect(formatAutonomy(0.75)).toBe('45 min')
    expect(formatAutonomy(1)).toBe('1 h')
    expect(formatAutonomy(1.5)).toBe('1 h 30 min')
    expect(formatAutonomy(null)).toBe('—')
  })

  it('expresa la antigüedad de un dato de forma legible', () => {
    const now = 1_000_000_000

    expect(formatAgo(now - 5_000, now)).toBe('hace 5 s')
    expect(formatAgo(now - 3 * 60_000, now)).toBe('hace 3 min')
    expect(formatAgo(now - 2 * 3_600_000, now)).toBe('hace 2 h')
    expect(formatAgo(now + 5_000, now)).toBe('hace 0 s')
  })
})
