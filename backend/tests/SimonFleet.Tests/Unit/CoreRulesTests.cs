using SimonFleet.Core.Auth;
using SimonFleet.Core.Privacy;
using SimonFleet.Core.Telemetry;

namespace SimonFleet.Tests.Unit;

public class DeviceIdMaskerTests
{
    [Theory]
    [InlineData("DEV-8F3A-XC54", "DEV-****-XC54")]
    [InlineData("DEV-9K2M-TR07", "DEV-****-TR07")]
    [InlineData("DEV-AB-CD-XC54", "DEV-****-XC54")]
    [InlineData("  DEV-8F3A-XC54  ", "DEV-****-XC54")]
    [InlineData("ABCDEFGH1234", "****1234")]
    [InlineData("DEV-XC54", "****")]
    [InlineData("AB12", "****")]
    [InlineData("", "****")]
    [InlineData(null, "****")]
    public void Enmascara_segun_el_formato(string? deviceId, string expected)
    {
        Assert.Equal(expected, DeviceIdMasker.MaskId(deviceId));
    }

    [Fact]
    public void El_segmento_intermedio_nunca_aparece_en_el_resultado()
    {
        Assert.DoesNotContain("8F3A", DeviceIdMasker.MaskId("DEV-8F3A-XC54"));
    }
}

public class PasswordHasherTests
{
    // Pocas iteraciones para que los tests sean rápidos; el valor queda guardado en el propio hash.
    private const int FastIterations = 1_000;

    [Fact]
    public void Verifica_la_contrasena_correcta_y_rechaza_la_incorrecta()
    {
        var hash = PasswordHasher.Hash("S3gura!", FastIterations);

        Assert.True(PasswordHasher.Verify("S3gura!", hash));
        Assert.False(PasswordHasher.Verify("s3gura!", hash));
    }

    [Fact]
    public void Cada_hash_usa_un_salt_distinto_y_nunca_contiene_la_contrasena()
    {
        var first = PasswordHasher.Hash("S3gura!", FastIterations);
        var second = PasswordHasher.Hash("S3gura!", FastIterations);

        Assert.NotEqual(first, second);
        Assert.DoesNotContain("S3gura!", first);
        Assert.StartsWith("pbkdf2-sha256$1000$", first);
    }

    [Fact]
    public void Por_defecto_usa_las_iteraciones_recomendadas()
    {
        Assert.StartsWith($"pbkdf2-sha256${PasswordHasher.DefaultIterations}$", PasswordHasher.Hash("S3gura!"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("texto-plano")]
    [InlineData("pbkdf2-sha256$abc$c2FsdA==$aGFzaA==")]
    [InlineData("pbkdf2-sha256$1000$no-base64$aGFzaA==")]
    [InlineData("otro-algoritmo$1000$c2FsdA==$aGFzaA==")]
    public void Un_hash_corrupto_se_rechaza_sin_lanzar_excepciones(string? storedHash)
    {
        Assert.False(PasswordHasher.Verify("S3gura!", storedHash));
    }
}

public class TelemetryValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static TelemetryInput Valid() =>
        new("DEV-8F3A-XC54", Now.AddSeconds(-5), 4.711, -74.0721, 42.5, 31.2, 88);

    [Fact]
    public void Una_lectura_correcta_no_tiene_errores()
    {
        Assert.Empty(TelemetryValidator.Validate(Valid(), Now));
    }

    [Fact]
    public void Acepta_un_pequeno_adelanto_del_reloj_del_dispositivo()
    {
        Assert.Empty(TelemetryValidator.Validate(Valid() with { RecordedAt = Now.AddMinutes(4) }, Now));
    }

    [Fact]
    public void Rechaza_lecturas_del_futuro_o_demasiado_antiguas()
    {
        Assert.Contains(TelemetryValidator.Validate(Valid() with { RecordedAt = Now.AddMinutes(6) }, Now),
            error => error.Field == "recordedAt");
        Assert.Contains(TelemetryValidator.Validate(Valid() with { RecordedAt = Now.AddDays(-31) }, Now),
            error => error.Field == "recordedAt");
    }

    [Theory]
    [InlineData(91, 0, "latitude")]
    [InlineData(-91, 0, "latitude")]
    [InlineData(0, 181, "longitude")]
    [InlineData(double.NaN, 0, "latitude")]
    public void Rechaza_coordenadas_fuera_de_rango(double latitude, double longitude, string field)
    {
        var errors = TelemetryValidator.Validate(Valid() with { Latitude = latitude, Longitude = longitude }, Now);

        Assert.Contains(errors, error => error.Field == field);
    }

    [Fact]
    public void Rechaza_valores_fisicamente_imposibles()
    {
        var errors = TelemetryValidator.Validate(
            Valid() with { DeviceId = " ", SpeedKmh = -1, FuelLiters = -0.5, TemperatureC = 500 }, Now);

        Assert.Equal(["deviceId", "speedKmh", "fuelLiters", "temperatureC"], errors.Select(error => error.Field));
    }
}
