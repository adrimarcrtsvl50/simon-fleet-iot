namespace SimonFleet.Core.Fuel;

/// <summary>
/// Cálculo predictivo de combustible: estima cuántas horas de autonomía le quedan a un vehículo
/// a partir de sus lecturas recientes.
/// </summary>
/// <remarks>
/// Algoritmo:
/// <list type="number">
/// <item>Se toma la ventana de lecturas más recientes (30 min por defecto).</item>
/// <item>Si hubo una recarga dentro de la ventana, solo cuentan las lecturas posteriores.</item>
/// <item>La tasa de consumo (L/h) es la pendiente de la recta de mínimos cuadrados sobre
/// (tiempo, litros). Usar regresión en lugar de «primera menos última» amortigua el ruido del sensor.</item>
/// <item><c>autonomía = combustible actual / tasa de consumo</c>.</item>
/// </list>
/// Es una función pura: no consulta el reloj ni la base de datos, lo que la hace determinista y fácil de probar.
/// </remarks>
public sealed class FuelPredictor
{
    private readonly FuelPredictorOptions _options;

    public FuelPredictor(FuelPredictorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public TimeSpan Window => _options.Window;

    public FuelPrediction Predict(IEnumerable<FuelSample> samples, double tankCapacityLiters)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tankCapacityLiters);

        var ordered = samples.OrderBy(sample => sample.Timestamp).ToArray();
        if (ordered.Length == 0)
        {
            return FuelPrediction.NoData;
        }

        var latest = ordered[^1];

        // 1. Ventana relativa a la última lectura (no al reloj): así un lote que llega tarde
        //    se evalúa igual que si hubiera llegado a tiempo.
        var windowStart = latest.Timestamp - _options.Window;
        var start = Array.FindIndex(ordered, sample => sample.Timestamp >= windowStart);

        // 2. Recarga: una subida brusca invalida el historial anterior a ella.
        var refuelThreshold = tankCapacityLiters * _options.RefuelThresholdFraction;
        var refuelDetected = false;
        for (var i = ordered.Length - 1; i > start; i--)
        {
            if (ordered[i].FuelLiters - ordered[i - 1].FuelLiters > refuelThreshold)
            {
                start = i;
                refuelDetected = true;
                break;
            }
        }

        var window = ordered.AsSpan(start);
        var span = latest.Timestamp - window[0].Timestamp;
        if (window.Length < _options.MinSamples || span < _options.MinSpan)
        {
            return new FuelPrediction(
                FuelStatus.InsufficientData, latest.FuelLiters, null, null, refuelDetected, window.Length);
        }

        // 3. Tasa de consumo: pendiente cambiada de signo (el combustible baja con el tiempo).
        var consumptionRate = -LeastSquaresSlopePerHour(window);
        if (consumptionRate < _options.MinConsumptionRateLph)
        {
            return new FuelPrediction(
                FuelStatus.Idle, latest.FuelLiters, Math.Max(consumptionRate, 0), null, refuelDetected, window.Length);
        }

        // 4. Autonomía y clasificación.
        var autonomyHours = latest.FuelLiters / consumptionRate;
        return new FuelPrediction(
            Classify(autonomyHours), latest.FuelLiters, consumptionRate, autonomyHours, refuelDetected, window.Length);
    }

    /// <summary>Crítico por debajo del umbral crítico, advertencia por debajo del de alerta, normal en el resto.</summary>
    private FuelStatus Classify(double autonomyHours)
    {
        if (autonomyHours < _options.CriticalThresholdHours)
        {
            return FuelStatus.Critical;
        }

        return autonomyHours < _options.AlertThresholdHours ? FuelStatus.Warning : FuelStatus.Normal;
    }

    /// <summary>Pendiente (litros por hora) de la recta de mínimos cuadrados sobre las lecturas.</summary>
    private static double LeastSquaresSlopePerHour(ReadOnlySpan<FuelSample> window)
    {
        var origin = window[0].Timestamp;
        double sumX = 0, sumY = 0;
        foreach (var sample in window)
        {
            sumX += (sample.Timestamp - origin).TotalHours;
            sumY += sample.FuelLiters;
        }

        var meanX = sumX / window.Length;
        var meanY = sumY / window.Length;

        double covariance = 0, variance = 0;
        foreach (var sample in window)
        {
            var dx = (sample.Timestamp - origin).TotalHours - meanX;
            covariance += dx * (sample.FuelLiters - meanY);
            variance += dx * dx;
        }

        return variance > 0 ? covariance / variance : 0;
    }
}
