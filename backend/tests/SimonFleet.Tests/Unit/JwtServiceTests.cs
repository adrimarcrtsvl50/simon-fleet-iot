using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using SimonFleet.Core.Auth;

namespace SimonFleet.Tests.Unit;

public class JwtServiceTests
{
    private const string Secret = "unit-test-secret-with-at-least-32-bytes!!";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
    private readonly JwtOptions _options = new() { Secret = Secret, Lifetime = TimeSpan.FromHours(1) };
    private readonly JwtService _jwt;

    public JwtServiceTests()
    {
        _jwt = new JwtService(_options, _time);
    }

    [Fact]
    public void Token_emitido_se_valida_y_conserva_los_claims()
    {
        var issued = _jwt.CreateToken("user-1", "admin@simon.test", Roles.Admin);

        var result = _jwt.Validate(issued.Token);

        Assert.True(result.IsValid);
        Assert.Equal("user-1", result.Claims!.Subject);
        Assert.Equal("admin@simon.test", result.Claims.Email);
        Assert.Equal(Roles.Admin, result.Claims.Role);
        Assert.Equal(_time.GetUtcNow(), result.Claims.IssuedAt);
        Assert.Equal(_time.GetUtcNow().AddHours(1), result.Claims.ExpiresAt);
        Assert.Equal(issued.ExpiresAt, result.Claims.ExpiresAt);
    }

    [Fact]
    public void Token_tiene_tres_segmentos_base64url_y_cabecera_HS256()
    {
        var token = _jwt.CreateToken("user-1", "a@b.co", Roles.User).Token;

        var segments = token.Split('.');
        Assert.Equal(3, segments.Length);
        Assert.DoesNotContain('=', token);
        Assert.DoesNotContain('+', token);
        Assert.DoesNotContain('/', token);
        Assert.Equal("""{"alg":"HS256","typ":"JWT"}""", Encoding.UTF8.GetString(Base64Url.DecodeFromChars(segments[0])));
    }

    [Fact]
    public void Firma_coincide_con_HMAC_SHA256_calculado_de_forma_independiente()
    {
        var token = _jwt.CreateToken("user-1", "a@b.co", Roles.User).Token;
        var lastDot = token.LastIndexOf('.');

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.ASCII.GetBytes(token[..lastDot]));

        Assert.Equal(Base64Url.EncodeToString(expected), token[(lastDot + 1)..]);
    }

    [Fact]
    public void Rechaza_token_con_firma_alterada()
    {
        var token = _jwt.CreateToken("user-1", "a@b.co", Roles.User).Token;
        var tampered = token[..^1] + (token[^1] == 'A' ? 'B' : 'A');

        Assert.Equal(JwtError.InvalidSignature, _jwt.Validate(tampered).Error);
    }

    [Fact]
    public void Rechaza_token_con_payload_alterado_para_escalar_privilegios()
    {
        var token = _jwt.CreateToken("user-1", "a@b.co", Roles.User).Token;
        var segments = token.Split('.');
        var payload = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(segments[1]))
            .Replace("\"role\":\"user\"", "\"role\":\"admin\"");
        var forged = $"{segments[0]}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload))}.{segments[2]}";

        Assert.Equal(JwtError.InvalidSignature, _jwt.Validate(forged).Error);
    }

    [Fact]
    public void Rechaza_token_firmado_con_otro_secreto()
    {
        var other = new JwtService(_options with { Secret = "another-secret-with-at-least-32-bytes!!!" }, _time);
        var token = other.CreateToken("user-1", "a@b.co", Roles.Admin).Token;

        Assert.Equal(JwtError.InvalidSignature, _jwt.Validate(token).Error);
    }

    [Fact]
    public void Rechaza_alg_none_aunque_no_traiga_firma_valida()
    {
        var header = Encode("""{"alg":"none","typ":"JWT"}""");
        var payload = _jwt.CreateToken("user-1", "a@b.co", Roles.Admin).Token.Split('.')[1];

        Assert.Equal(JwtError.UnsupportedAlgorithm, _jwt.Validate($"{header}.{payload}.AAAA").Error);
        Assert.Equal(JwtError.Malformed, _jwt.Validate($"{header}.{payload}.").Error);
    }

    [Theory]
    [InlineData("HS384")]
    [InlineData("RS256")]
    [InlineData("hs256")]
    public void Rechaza_algoritmos_distintos_de_HS256(string algorithm)
    {
        var token = SignManually($$"""{"alg":"{{algorithm}}","typ":"JWT"}""", ValidPayload());

        Assert.Equal(JwtError.UnsupportedAlgorithm, _jwt.Validate(token).Error);
    }

    [Fact]
    public void Token_expira_al_cumplirse_la_vigencia_mas_la_tolerancia()
    {
        var token = _jwt.CreateToken("user-1", "a@b.co", Roles.User).Token;

        _time.Advance(TimeSpan.FromMinutes(59));
        Assert.True(_jwt.Validate(token).IsValid);

        // Dentro de la tolerancia de reloj (30 s) todavía se acepta.
        _time.Advance(TimeSpan.FromSeconds(80));
        Assert.True(_jwt.Validate(token).IsValid);

        _time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(JwtError.Expired, _jwt.Validate(token).Error);
    }

    [Fact]
    public void Rechaza_token_que_todavia_no_es_valido()
    {
        var nbf = _time.GetUtcNow().AddMinutes(10).ToUnixTimeSeconds();
        var token = SignManually(ValidHeader, ValidPayload(extra: $",\"nbf\":{nbf}"));

        Assert.Equal(JwtError.NotYetValid, _jwt.Validate(token).Error);
    }

    [Fact]
    public void Rechaza_token_sin_exp()
    {
        var token = SignManually(ValidHeader,
            """{"sub":"1","email":"a@b.co","role":"admin","iss":"simon-fleet","aud":"simon-fleet-clients"}""");

        Assert.Equal(JwtError.InvalidClaims, _jwt.Validate(token).Error);
    }

    [Fact]
    public void Rechaza_rol_desconocido_aunque_la_firma_sea_valida()
    {
        var token = SignManually(ValidHeader, ValidPayload(role: "superadmin"));

        Assert.Equal(JwtError.InvalidClaims, _jwt.Validate(token).Error);
    }

    [Fact]
    public void Rechaza_emisor_y_audiencia_incorrectos()
    {
        Assert.Equal(JwtError.InvalidIssuer, _jwt.Validate(SignManually(ValidHeader, ValidPayload(issuer: "otro"))).Error);
        Assert.Equal(JwtError.InvalidAudience, _jwt.Validate(SignManually(ValidHeader, ValidPayload(audience: "otra"))).Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-es-un-token")]
    [InlineData("solo.dos")]
    [InlineData("a.b.c.d")]
    [InlineData("..")]
    [InlineData("a..c")]
    [InlineData("###.###.###")]
    [InlineData("YQ==.YQ==.YQ==")]
    public void Rechaza_formatos_invalidos_sin_lanzar_excepciones(string? token)
    {
        Assert.Equal(JwtError.Malformed, _jwt.Validate(token).Error);
    }

    [Fact]
    public void Rechaza_segmentos_que_no_son_JSON()
    {
        var notJson = Encode("esto no es json");

        Assert.Equal(JwtError.Malformed, _jwt.Validate($"{notJson}.{notJson}.AAAA").Error);
        Assert.Equal(JwtError.Malformed, _jwt.Validate(SignManually(ValidHeader, "esto no es json")).Error);
    }

    [Fact]
    public void Rechaza_tokens_desproporcionadamente_largos()
    {
        Assert.Equal(JwtError.Malformed, _jwt.Validate(new string('a', 5000)).Error);
    }

    [Fact]
    public void No_permite_secretos_cortos_ni_roles_desconocidos()
    {
        Assert.Throws<ArgumentException>(() => new JwtService(new JwtOptions { Secret = "corto" }, _time));
        Assert.Throws<ArgumentException>(() => _jwt.CreateToken("user-1", "a@b.co", "root"));
    }

    private const string ValidHeader = """{"alg":"HS256","typ":"JWT"}""";

    private string ValidPayload(
        string role = Roles.Admin,
        string issuer = "simon-fleet",
        string audience = "simon-fleet-clients",
        string extra = "")
    {
        var exp = _time.GetUtcNow().AddHours(1).ToUnixTimeSeconds();
        return $$"""{"sub":"1","email":"a@b.co","role":"{{role}}","iss":"{{issuer}}","aud":"{{audience}}","exp":{{exp}}{{extra}}}""";
    }

    /// <summary>Construye un token con firma válida para probar la validación de cabecera y claims.</summary>
    private static string SignManually(string headerJson, string payloadJson)
    {
        var signingInput = $"{Encode(headerJson)}.{Encode(payloadJson)}";
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.ASCII.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url.EncodeToString(signature)}";
    }

    private static string Encode(string value) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(value));
}
