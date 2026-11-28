using SimonFleet.Core.Fuel;

namespace SimonFleet.Tests.Unit;

public class LowFuelAlertPolicyTests
{
    private readonly LowFuelAlertPolicy _policy = new(new FuelPredictorOptions());

    [Fact]
    public void Sin_alerta_activa_y_autonomia_baja_se_crea_una_alerta()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Warning, autonomy: 0.8), activeSeverity: null);

        Assert.Equal(new AlertDecision(AlertAction.Raise, AlertSeverity.Warning), decision);
    }

    [Fact]
    public void Si_la_autonomia_ya_es_critica_la_alerta_nace_critica()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Critical, autonomy: 0.3), activeSeverity: null);

        Assert.Equal(new AlertDecision(AlertAction.Raise, AlertSeverity.Critical), decision);
    }

    [Theory]
    [InlineData(FuelStatus.Normal)]
    [InlineData(FuelStatus.Idle)]
    [InlineData(FuelStatus.InsufficientData)]
    public void Sin_alerta_activa_y_sin_riesgo_no_se_hace_nada(FuelStatus status)
    {
        Assert.Equal(AlertDecision.None, _policy.Decide(Prediction(status, autonomy: null), activeSeverity: null));
    }

    [Fact]
    public void Con_alerta_activa_no_se_duplica()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Warning, autonomy: 0.7), AlertSeverity.Warning);

        Assert.Equal(AlertDecision.None, decision);
    }

    [Fact]
    public void La_alerta_se_escala_cuando_la_autonomia_pasa_a_critica()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Critical, autonomy: 0.4), AlertSeverity.Warning);

        Assert.Equal(new AlertDecision(AlertAction.Escalate, AlertSeverity.Critical), decision);
    }

    [Fact]
    public void Una_alerta_critica_no_baja_de_severidad()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Warning, autonomy: 0.6), AlertSeverity.Critical);

        Assert.Equal(AlertDecision.None, decision);
    }

    [Fact]
    public void Histeresis_entre_1_y_1_2_horas_la_alerta_sigue_activa()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Normal, autonomy: 1.1), AlertSeverity.Warning);

        Assert.Equal(AlertDecision.None, decision);
    }

    [Fact]
    public void La_alerta_se_resuelve_al_superar_el_umbral_de_resolucion()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Normal, autonomy: 1.25), AlertSeverity.Warning);

        Assert.Equal(AlertAction.Resolve, decision.Action);
    }

    [Fact]
    public void La_alerta_se_resuelve_al_detectar_una_recarga()
    {
        var afterRefuel = Prediction(FuelStatus.InsufficientData, autonomy: null) with { RefuelDetected = true };

        Assert.Equal(AlertAction.Resolve, _policy.Decide(afterRefuel, AlertSeverity.Critical).Action);
    }

    [Fact]
    public void Un_vehiculo_detenido_con_poco_combustible_conserva_su_alerta()
    {
        var decision = _policy.Decide(Prediction(FuelStatus.Idle, autonomy: null), AlertSeverity.Warning);

        Assert.Equal(AlertDecision.None, decision);
    }

    [Fact]
    public void El_umbral_de_resolucion_no_puede_ser_menor_que_el_de_alerta()
    {
        var invalid = new FuelPredictorOptions { AlertThresholdHours = 1, ResolveThresholdHours = 0.9 };

        Assert.Throws<ArgumentException>(() => new LowFuelAlertPolicy(invalid));
    }

    private static FuelPrediction Prediction(FuelStatus status, double? autonomy) =>
        new(status, CurrentFuelLiters: 10, ConsumptionRateLph: autonomy is null ? null : 10 / autonomy, autonomy,
            RefuelDetected: false, SamplesUsed: 20);
}
