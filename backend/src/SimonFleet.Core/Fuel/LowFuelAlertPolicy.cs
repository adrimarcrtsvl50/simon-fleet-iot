namespace SimonFleet.Core.Fuel;

/// <summary>Gravedad: warning por debajo de 1 h, critical por debajo de 30 min.</summary>
public enum AlertSeverity
{
    Warning,
    Critical,
}

/// <summary>Qué hacer con la alerta activa: nada, crearla, escalarla o resolverla.</summary>
public enum AlertAction
{
    None,
    Raise,
    Escalate,
    Resolve,
}

public readonly record struct AlertDecision(AlertAction Action, AlertSeverity? Severity = null)
{
    public static AlertDecision None { get; } = new(AlertAction.None);
}

/// <summary>
/// Decide la alerta a partir de la predicción y de la alerta activa. Función pura.
/// Sin alerta y autonomía baja: se crea una. Si cae a crítica: se escala.
/// Se resuelve al superar 1,2 h o al detectar recarga. Entre 1 h y 1,2 h no se hace nada.
/// </summary>
public sealed class LowFuelAlertPolicy
{
    private readonly FuelPredictorOptions _options;

    public LowFuelAlertPolicy(FuelPredictorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ResolveThresholdHours < options.AlertThresholdHours)
            throw new ArgumentException("El umbral de resolución no puede ser menor que el umbral de alerta.", nameof(options));

        _options = options;
    }

    public AlertDecision Decide(FuelPrediction prediction, AlertSeverity? activeSeverity)
    {
        ArgumentNullException.ThrowIfNull(prediction);

        if (activeSeverity is null)
            return prediction.IsLow ? new AlertDecision(AlertAction.Raise, SeverityOf(prediction)) : AlertDecision.None;

        if (prediction.IsLow)
            return prediction.Status == FuelStatus.Critical && activeSeverity == AlertSeverity.Warning
                ? new AlertDecision(AlertAction.Escalate, AlertSeverity.Critical)
                : AlertDecision.None;

        var recovered = prediction.AutonomyHours is { } autonomy && autonomy >= _options.ResolveThresholdHours;
        return recovered || prediction.RefuelDetected ? new AlertDecision(AlertAction.Resolve) : AlertDecision.None;
    }

    private static AlertSeverity SeverityOf(FuelPrediction prediction) =>
        prediction.Status == FuelStatus.Critical ? AlertSeverity.Critical : AlertSeverity.Warning;
}
