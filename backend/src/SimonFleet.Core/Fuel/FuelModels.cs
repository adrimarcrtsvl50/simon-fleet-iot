namespace SimonFleet.Core.Fuel;

/// <summary>Lectura del sensor de combustible en un instante.</summary>
public readonly record struct FuelSample(DateTimeOffset Timestamp, double FuelLiters);

/// <summary>Estado de combustible de un vehículo según la predicción.</summary>
public enum FuelStatus
{
    /// <summary>No hay lecturas suficientes para estimar el consumo.</summary>
    InsufficientData,

    /// <summary>El vehículo no está consumiendo (detenido o apagado).</summary>
    Idle,

    /// <summary>Autonomía por encima del umbral de alerta.</summary>
    Normal,

    /// <summary>Autonomía inferior al umbral de alerta (1 hora por defecto).</summary>
    Warning,

    /// <summary>Autonomía inferior al umbral crítico (30 minutos por defecto).</summary>
    Critical,
}

/// <summary>Resultado del cálculo predictivo de combustible.</summary>
/// <param name="Status">Clasificación del estado.</param>
/// <param name="CurrentFuelLiters">Última lectura de combustible, si existe.</param>
/// <param name="ConsumptionRateLph">Tasa de consumo estimada, en litros por hora.</param>
/// <param name="AutonomyHours">Horas de autonomía restantes al ritmo actual.</param>
/// <param name="RefuelDetected">Indica si se detectó una recarga dentro de la ventana analizada.</param>
/// <param name="SamplesUsed">Número de lecturas usadas en la regresión.</param>
public sealed record FuelPrediction(
    FuelStatus Status,
    double? CurrentFuelLiters,
    double? ConsumptionRateLph,
    double? AutonomyHours,
    bool RefuelDetected,
    int SamplesUsed)
{
    public static FuelPrediction NoData { get; } = new(FuelStatus.InsufficientData, null, null, null, false, 0);

    public bool IsLow => Status is FuelStatus.Warning or FuelStatus.Critical;
}

/// <summary>Parámetros del cálculo predictivo y de la política de alertas.</summary>
public sealed record FuelPredictorOptions
{
    /// <summary>Ventana de lecturas recientes sobre la que se estima el consumo.</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Mínimo de lecturas para considerar fiable la estimación.</summary>
    public int MinSamples { get; init; } = 3;

    /// <summary>Tiempo mínimo cubierto por las lecturas para considerar fiable la estimación.</summary>
    public TimeSpan MinSpan { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Subida entre lecturas consecutivas (fracción del tanque) que se interpreta como recarga.</summary>
    public double RefuelThresholdFraction { get; init; } = 0.05;

    /// <summary>Consumo por debajo del cual el vehículo se considera detenido (L/h).</summary>
    public double MinConsumptionRateLph { get; init; } = 0.1;

    /// <summary>Autonomía por debajo de la cual se genera la alerta (horas).</summary>
    public double AlertThresholdHours { get; init; } = 1.0;

    /// <summary>Autonomía por debajo de la cual la alerta es crítica (horas).</summary>
    public double CriticalThresholdHours { get; init; } = 0.5;

    /// <summary>
    /// Autonomía a partir de la cual una alerta activa se da por resuelta (horas).
    /// Es mayor que <see cref="AlertThresholdHours"/> para dar histéresis y evitar que la alerta
    /// parpadee cuando la autonomía oscila alrededor del umbral.
    /// </summary>
    public double ResolveThresholdHours { get; init; } = 1.2;
}
