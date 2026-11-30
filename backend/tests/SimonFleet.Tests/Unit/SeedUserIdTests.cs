using SimonFleet.Api.Data;

namespace SimonFleet.Tests.Unit;

public class SeedUserIdTests
{
    private const string AdminEmail = "admin@simonfleet.test";

    [Fact]
    public void El_mismo_correo_produce_siempre_el_mismo_identificador() =>
        Assert.All([AdminEmail, "  ADMIN@SimonFleet.test "], email =>
            Assert.Equal(DatabaseInitializer.SeedUserId(AdminEmail), DatabaseInitializer.SeedUserId(email)));

    [Fact]
    public void Correos_distintos_producen_identificadores_distintos() =>
        Assert.NotEqual(DatabaseInitializer.SeedUserId(AdminEmail), DatabaseInitializer.SeedUserId("operador@simonfleet.test"));

    [Fact]
    public void El_identificador_tiene_formato_de_uuid_version_8() =>
        Assert.Equal((8, 0x8), (DatabaseInitializer.SeedUserId(AdminEmail).Version, DatabaseInitializer.SeedUserId(AdminEmail).Variant & 0xC));
}
