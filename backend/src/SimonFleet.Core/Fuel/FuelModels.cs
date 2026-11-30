namespace SimonFleet.Core.Fuel;

/// <summary>Lectura del sensor de combustible en un instante.</summary>
public readonly record struct FuelSample(DateTimeOffset Timestamp, double FuelLiters);

/// <summary>Estado: datos insuficientes, detenido, normal, alerta (menos de 1 h) o crítico (menos de 30 min).</summary>
public enum FuelStatus
{
    InsufficientData,
    Idle,
    Normal,
    Warning,
    Critical,
}

/// <summary>Resultado del cálculo: estado, litros actuales, consumo (L/h), autonomía, recarga detectada y lecturas usadas.</summary>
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

/// <summary>
/// Ventana de 30 min, mínimo 3 lecturas y 5 min de span. Una subida del 5 % del tanque es recarga.
/// Menos de 0,1 L/h es detenido. Alerta por debajo de 1 h, crítica por debajo de 30 min,
/// y se resuelve desde 1,2 h para que no parpadee alrededor del umbral.
/// </summary>
public sealed record FuelPredictorOptions
{
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(30);
    public int MinSamples { get; init; } = 3;
    public TimeSpan MinSpan { get; init; } = TimeSpan.FromMinutes(5);
    public double RefuelThresholdFraction { get; init; } = 0.05;
    public double MinConsumptionRateLph { get; init; } = 0.1;
    public double AlertThresholdHours { get; init; } = 1.0;
    public double CriticalThresholdHours { get; init; } = 0.5;
    public double ResolveThresholdHours { get; init; } = 1.2;
}
