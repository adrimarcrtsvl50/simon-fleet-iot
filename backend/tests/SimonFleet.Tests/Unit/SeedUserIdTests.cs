using SimonFleet.Api.Data;

namespace SimonFleet.Tests.Unit;

public class SeedUserIdTests
{
    private const string AdminEmail = "admin@simonfleet.test";

    [Fact]
    public void El_mismo_correo_produce_siempre_el_mismo_identificador()
    {
        var id = DatabaseInitializer.SeedUserId(AdminEmail);

        Assert.Equal(id, DatabaseInitializer.SeedUserId(AdminEmail));
        Assert.Equal(id, DatabaseInitializer.SeedUserId("  ADMIN@SimonFleet.test "));
    }

    [Fact]
    public void Correos_distintos_producen_identificadores_distintos()
    {
        Assert.NotEqual(
            DatabaseInitializer.SeedUserId(AdminEmail),
            DatabaseInitializer.SeedUserId("operador@simonfleet.test"));
    }

    [Fact]
    public void El_identificador_tiene_formato_de_uuid_version_8()
    {
        var id = DatabaseInitializer.SeedUserId(AdminEmail);

        Assert.Equal(8, id.Version);
        Assert.Equal(0x8, id.Variant & 0xC);
    }
}
