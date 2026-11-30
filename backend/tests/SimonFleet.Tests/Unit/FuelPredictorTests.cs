using SimonFleet.Core.Fuel;

namespace SimonFleet.Tests.Unit;

public class FuelPredictorTests
{
    private const double TankLiters = 60;
    private static readonly DateTimeOffset Start = new(2026, 11, 27, 8, 0, 0, TimeSpan.Zero);

    private readonly FuelPredictor _predictor = new(new FuelPredictorOptions());

    [Fact]
    public void Consumo_constante_da_la_tasa_y_la_autonomia_exactas()
    {
        // 12 L/h durante 20 min: de 30 L a 26 L → quedan 26 / 12 ≈ 2.17 h.
        var samples = Linear(startFuel: 30, rateLph: 12, minutes: 20);

        var prediction = _predictor.Predict(samples, TankLiters);

        Assert.Equal(FuelStatus.Normal, prediction.Status);
        Assert.Equal(12, prediction.ConsumptionRateLph!.Value, precision: 6);
        Assert.Equal(26.0 / 12.0, prediction.AutonomyHours!.Value, precision: 6);
        Assert.Equal(26, prediction.CurrentFuelLiters!.Value, precision: 6);
        Assert.False(prediction.RefuelDetected);
    }

    [Fact]
    public void Autonomia_menor_a_una_hora_es_alerta()
    {
        // 20 L/h y quedan 15 L → 0.75 h.
        var samples = Linear(startFuel: 15 + 20.0 / 3, rateLph: 20, minutes: 20);

        var prediction = _predictor.Predict(samples, TankLiters);

        Assert.Equal(FuelStatus.Warning, prediction.Status);
        Assert.Equal(0.75, prediction.AutonomyHours!.Value, precision: 6);
        Assert.True(prediction.IsLow);
    }

    [Fact]
    public void Autonomia_menor_a_media_hora_es_critica()
    {
        // 20 L/h y quedan 8 L → 0.4 h.
        var samples = Linear(startFuel: 8 + 20.0 / 3, rateLph: 20, minutes: 20);

        Assert.Equal(FuelStatus.Critical, _predictor.Predict(samples, TankLiters).Status);
    }

    [Theory]
    [InlineData(20.2, FuelStatus.Normal)]   // 1.01 h → todavía no alerta
    [InlineData(19.8, FuelStatus.Warning)]  // 0.99 h → alerta
    public void El_umbral_de_alerta_es_una_hora(double currentFuel, FuelStatus expected)
    {
        var samples = Linear(startFuel: currentFuel + 20.0 / 3, rateLph: 20, minutes: 20);

        Assert.Equal(expected, _predictor.Predict(samples, TankLiters).Status);
    }

    [Fact]
    public void Una_recarga_descarta_el_historial_anterior()
    {
        // 15 min consumiendo a 30 L/h, recarga hasta 55 L y 10 min más a 6 L/h.
        var before = Linear(startFuel: 12, rateLph: 30, minutes: 15);
        var after = Linear(startFuel: 55, rateLph: 6, minutes: 10, startAt: Start.AddMinutes(16));

        var prediction = _predictor.Predict([.. before, .. after], TankLiters);

        Assert.True(prediction.RefuelDetected);
        Assert.Equal(FuelStatus.Normal, prediction.Status);
        Assert.Equal(6, prediction.ConsumptionRateLph!.Value, precision: 6);
        Assert.Equal(after.Count, prediction.SamplesUsed);
    }

    [Fact]
    public void Justo_despues_de_recargar_no_hay_datos_suficientes()
    {
        var before = Linear(startFuel: 12, rateLph: 30, minutes: 15);
        var after = Linear(startFuel: 55, rateLph: 6, minutes: 2, startAt: Start.AddMinutes(16));

        var prediction = _predictor.Predict([.. before, .. after], TankLiters);

        Assert.Equal(FuelStatus.InsufficientData, prediction.Status);
        Assert.True(prediction.RefuelDetected);
        Assert.Null(prediction.AutonomyHours);
    }

    [Fact]
    public void Vehiculo_detenido_no_tiene_autonomia_estimada()
    {
        var samples = Linear(startFuel: 5, rateLph: 0, minutes: 20);

        var prediction = _predictor.Predict(samples, TankLiters);

        Assert.Equal(FuelStatus.Idle, prediction.Status);
        Assert.Null(prediction.AutonomyHours);
        Assert.False(prediction.IsLow);
    }

    [Fact]
    public void Sin_lecturas_no_hay_prediccion()
    {
        Assert.Same(FuelPrediction.NoData, _predictor.Predict([], TankLiters));
    }

    [Fact]
    public void Con_pocas_lecturas_o_poco_tiempo_no_hay_prediccion()
    {
        var twoSamples = new[] { new FuelSample(Start, 30), new FuelSample(Start.AddMinutes(10), 28) };
        var fourMinutes = Linear(startFuel: 30, rateLph: 12, minutes: 4);

        Assert.Equal(FuelStatus.InsufficientData, _predictor.Predict(twoSamples, TankLiters).Status);
        Assert.Equal(FuelStatus.InsufficientData, _predictor.Predict(fourMinutes, TankLiters).Status);
    }

    [Fact]
    public void Solo_cuenta_la_ventana_reciente()
    {
        // Hace una hora consumía 40 L/h; en los últimos 30 min consume 6 L/h.
        var old = Linear(startFuel: 60, rateLph: 40, minutes: 30);
        var recent = Linear(startFuel: 40, rateLph: 6, minutes: 30, startAt: Start.AddMinutes(31));

        var prediction = _predictor.Predict([.. old, .. recent], TankLiters);

        Assert.Equal(6, prediction.ConsumptionRateLph!.Value, precision: 6);
        Assert.Equal(recent.Count, prediction.SamplesUsed);
    }

    [Fact]
    public void La_regresion_amortigua_el_ruido_del_sensor()
    {
        var random = new Random(42);
        var noisy = Linear(startFuel: 30, rateLph: 12, minutes: 30)
            .Select(sample => sample with { FuelLiters = sample.FuelLiters + (random.NextDouble() - 0.5) * 0.4 })
            .ToList();

        var prediction = _predictor.Predict(noisy, TankLiters);

        // Ruido de ±0.2 L sobre una caída de 6 L: el error de la tasa queda por debajo del 5 %.
        Assert.InRange(prediction.ConsumptionRateLph!.Value, 11.4, 12.6);
        Assert.False(prediction.RefuelDetected);
    }

    [Fact]
    public void El_orden_de_llegada_de_las_lecturas_no_altera_el_resultado()
    {
        var samples = Linear(startFuel: 30, rateLph: 12, minutes: 20);
        var shuffled = samples.OrderBy(sample => sample.Timestamp.Second % 7).ThenByDescending(s => s.Timestamp).ToList();

        Assert.Equal(_predictor.Predict(samples, TankLiters), _predictor.Predict(shuffled, TankLiters));
    }

    [Fact]
    public void La_capacidad_del_tanque_debe_ser_positiva()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _predictor.Predict([], 0));
    }

    /// <summary>Lecturas cada 30 s con consumo constante.</summary>
    private static List<FuelSample> Linear(double startFuel, double rateLph, int minutes, DateTimeOffset? startAt = null)
    {
        var origin = startAt ?? Start;
        return Enumerable.Range(0, minutes * 2 + 1)
            .Select(i => TimeSpan.FromSeconds(i * 30))
            .Select(elapsed => new FuelSample(origin + elapsed, startFuel - rateLph * elapsed.TotalHours))
            .ToList();
    }
}
