namespace SimonFleet.Core.Fuel;

/// <summary>Gravedad de una alerta de combustible.</summary>
public enum AlertSeverity
{
    /// <summary>Autonomía por debajo de una hora.</summary>
    Warning,

    /// <summary>Autonomía por debajo de 30 minutos.</summary>
    Critical,
}

public enum AlertAction
{
    /// <summary>No hay que cambiar nada.</summary>
    None,

    /// <summary>Crear una alerta nueva.</summary>
    Raise,

    /// <summary>Subir la severidad de la alerta activa.</summary>
    Escalate,

    /// <summary>Dar por resuelta la alerta activa.</summary>
    Resolve,
}

public readonly record struct AlertDecision(AlertAction Action, AlertSeverity? Severity = null)
{
    public static AlertDecision None { get; } = new(AlertAction.None);
}

/// <summary>
/// Decide qué hacer con la alerta de combustible de un vehículo a partir de la predicción
/// y de la alerta que ya tenga activa. Función pura, sin acceso a datos.
/// </summary>
/// <remarks>
/// Reglas:
/// <list type="bullet">
/// <item>Sin alerta activa y autonomía por debajo del umbral → se crea una (nunca hay dos activas).</item>
/// <item>Alerta activa y la autonomía cae por debajo del umbral crítico → se escala.</item>
/// <item>Alerta activa y la autonomía supera el umbral de resolución, o se detecta una recarga → se resuelve.</item>
/// <item>Entre el umbral de alerta y el de resolución no se hace nada: esa banda de histéresis evita el parpadeo.</item>
/// </list>
/// </remarks>
public sealed class LowFuelAlertPolicy
{
    private readonly FuelPredictorOptions _options;

    public LowFuelAlertPolicy(FuelPredictorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ResolveThresholdHours < options.AlertThresholdHours)
        {
            throw new ArgumentException(
                "El umbral de resolución no puede ser menor que el umbral de alerta.", nameof(options));
        }

        _options = options;
    }

    public AlertDecision Decide(FuelPrediction prediction, AlertSeverity? activeSeverity)
    {
        ArgumentNullException.ThrowIfNull(prediction);

        if (activeSeverity is null)
        {
            return prediction.IsLow
                ? new AlertDecision(AlertAction.Raise, SeverityOf(prediction))
                : AlertDecision.None;
        }

        if (prediction.IsLow)
        {
            return prediction.Status == FuelStatus.Critical && activeSeverity == AlertSeverity.Warning
                ? new AlertDecision(AlertAction.Escalate, AlertSeverity.Critical)
                : AlertDecision.None;
        }

        var recovered = prediction.AutonomyHours is { } autonomy && autonomy >= _options.ResolveThresholdHours;
        return recovered || prediction.RefuelDetected
            ? new AlertDecision(AlertAction.Resolve)
            : AlertDecision.None;
    }

    private static AlertSeverity SeverityOf(FuelPrediction prediction) =>
        prediction.Status == FuelStatus.Critical ? AlertSeverity.Critical : AlertSeverity.Warning;
}
