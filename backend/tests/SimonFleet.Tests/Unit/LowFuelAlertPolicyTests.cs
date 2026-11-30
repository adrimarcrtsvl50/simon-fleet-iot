using SimonFleet.Core.Fuel;

namespace SimonFleet.Tests.Unit;

public class LowFuelAlertPolicyTests
{
    private readonly LowFuelAlertPolicy _policy = new(new FuelPredictorOptions());

    [Fact]
    public void Sin_alerta_activa_y_autonomia_baja_se_crea_una_alerta() =>
        Assert.Equal(
            new AlertDecision(AlertAction.Raise, AlertSeverity.Warning),
            _policy.Decide(Prediction(FuelStatus.Warning, autonomy: 0.8), activeSeverity: null));

    [Fact]
    public void Si_la_autonomia_ya_es_critica_la_alerta_nace_critica() =>
        Assert.Equal(
            new AlertDecision(AlertAction.Raise, AlertSeverity.Critical),
            _policy.Decide(Prediction(FuelStatus.Critical, autonomy: 0.3), activeSeverity: null));

    [Theory]
    [InlineData(FuelStatus.Normal)]
    [InlineData(FuelStatus.Idle)]
    [InlineData(FuelStatus.InsufficientData)]
    public void Sin_alerta_activa_y_sin_riesgo_no_se_hace_nada(FuelStatus status) =>
        Assert.Equal(AlertDecision.None, _policy.Decide(Prediction(status, autonomy: null), activeSeverity: null));

    [Fact]
    public void Con_alerta_activa_no_se_duplica() =>
        Assert.Equal(AlertDecision.None, _policy.Decide(Prediction(FuelStatus.Warning, autonomy: 0.7), AlertSeverity.Warning));

    [Fact]
    public void La_alerta_se_escala_cuando_la_autonomia_pasa_a_critica() =>
        Assert.Equal(
            new AlertDecision(AlertAction.Escalate, AlertSeverity.Critical),
            _policy.Decide(Prediction(FuelStatus.Critical, autonomy: 0.4), AlertSeverity.Warning));

    [Fact]
    public void Una_alerta_critica_no_baja_de_severidad() =>
        Assert.Equal(AlertDecision.None, _policy.Decide(Prediction(FuelStatus.Warning, autonomy: 0.6), AlertSeverity.Critical));

    [Fact]
    public void Histeresis_entre_1_y_1_2_horas_la_alerta_sigue_activa() =>
        Assert.Equal(AlertDecision.None, _policy.Decide(Prediction(FuelStatus.Normal, autonomy: 1.1), AlertSeverity.Warning));

    [Fact]
    public void La_alerta_se_resuelve_al_superar_el_umbral_de_resolucion() =>
        Assert.Equal(AlertAction.Resolve, _policy.Decide(Prediction(FuelStatus.Normal, autonomy: 1.25), AlertSeverity.Warning).Action);

    [Fact]
    public void La_alerta_se_resuelve_al_detectar_una_recarga()
    {
        var afterRefuel = Prediction(FuelStatus.InsufficientData, autonomy: null) with { RefuelDetected = true };
        Assert.Equal(AlertAction.Resolve, _policy.Decide(afterRefuel, AlertSeverity.Critical).Action);
    }

    [Fact]
    public void Un_vehiculo_detenido_con_poco_combustible_conserva_su_alerta() =>
        Assert.Equal(AlertDecision.None, _policy.Decide(Prediction(FuelStatus.Idle, autonomy: null), AlertSeverity.Warning));

    [Fact]
    public void El_umbral_de_resolucion_no_puede_ser_menor_que_el_de_alerta() =>
        Assert.Throws<ArgumentException>(() => new LowFuelAlertPolicy(
            new FuelPredictorOptions { AlertThresholdHours = 1, ResolveThresholdHours = 0.9 }));

    private static FuelPrediction Prediction(FuelStatus status, double? autonomy) =>
        new(status, CurrentFuelLiters: 10, ConsumptionRateLph: autonomy is null ? null : 10 / autonomy, autonomy,
            RefuelDetected: false, SamplesUsed: 20);
}
