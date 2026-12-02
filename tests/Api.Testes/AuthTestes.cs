// Testes da API do portal em Development (chave e usuários de DEV).
// Rodar:  dotnet test tests/Api.Testes   (ou o comando com container no README)
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Api.Testes;

public sealed class PortalFactory : WebApplicationFactory<Program>
{
    public static string RaizPortal { get; } = AcharRaiz();

    private static string AcharRaiz()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "dev-keys")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("dev-keys/ não encontrado");
    }

    public PortalFactory()
    {
        // Variáveis de ambiente valem já no topo do Program.cs (antes do Build)
        Environment.SetEnvironmentVariable("Jwt__PrivateKeyPath", Path.Combine(RaizPortal, "dev-keys", "dev-private.pem"));
        Environment.SetEnvironmentVariable("Usuarios__Arquivo", Path.Combine(RaizPortal, "dev", "usuarios.dev.json"));
        Environment.SetEnvironmentVariable("Jwt__PublicKeyPem", File.ReadAllText(Path.Combine(RaizPortal, "dev-keys", "dev-public.pem")));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseContentRoot(Path.Combine(RaizPortal, "src", "Api"));
    }
}

public class AuthTestes(PortalFactory fabrica) : IClassFixture<PortalFactory>
{
    private readonly HttpClient _http = fabrica.CreateClient();

    private async Task<JsonElement> Logar(string usuario, string senha)
    {
        var r = await _http.PostAsJsonAsync("/api/auth/login", new { usuario, senha });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Login_dev_retorna_token_e_usuario()
    {
        var corpo = await Logar("grupo1", "grupo1");
        Assert.False(string.IsNullOrWhiteSpace(corpo.GetProperty("token").GetString()));
        var u = corpo.GetProperty("usuario");
        Assert.Equal("grupo1", u.GetProperty("usuario").GetString());
        Assert.Equal("grupo", u.GetProperty("role").GetString());
        Assert.Equal("pecas", u.GetProperty("grupo").GetString());
        var expira = corpo.GetProperty("expiraEm").GetDateTimeOffset();
        Assert.InRange(expira - DateTimeOffset.UtcNow, TimeSpan.FromHours(7.9), TimeSpan.FromHours(8.1));
    }

    [Fact]
    public async Task Token_valida_com_JWKS_e_com_PEM_publico_como_nos_modulos()
    {
        var token = (await Logar("admin", "admin")).GetProperty("token").GetString()!;

        // 1) Chave do JWKS
        var jwks = await _http.GetFromJsonAsync<JsonElement>("/.well-known/jwks.json");
        var k = jwks.GetProperty("keys")[0];
        Assert.Equal("RS256", k.GetProperty("alg").GetString());
        var rsaJwks = RSA.Create();
        rsaJwks.ImportParameters(new RSAParameters
        {
            Modulus = Base64UrlEncoder.DecodeBytes(k.GetProperty("n").GetString()),
            Exponent = Base64UrlEncoder.DecodeBytes(k.GetProperty("e").GetString()),
        });

        // 2) PEM público de dev SEM kid — exatamente como o template dos grupos valida
        var rsaPem = RSA.Create();
        rsaPem.ImportFromPem(File.ReadAllText(Path.Combine(PortalFactory.RaizPortal, "dev-keys", "dev-public.pem")));

        foreach (var chave in new SecurityKey[] { new RsaSecurityKey(rsaJwks), new RsaSecurityKey(rsaPem) })
        {
            var resultado = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidIssuer = "gow-garage",
                ValidAudience = "gow-garage-api",
                IssuerSigningKey = chave,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            });
            Assert.True(resultado.IsValid, resultado.Exception?.Message);
            Assert.Equal("admin", resultado.Claims["sub"]);
            Assert.Equal("admin", resultado.Claims["role"]);
            Assert.Equal("", resultado.Claims["grupo"]);
            Assert.True(resultado.Claims.ContainsKey("name"));
        }

        var jwt = new JsonWebToken(token);
        Assert.Equal("RS256", jwt.Alg);
        Assert.Equal(k.GetProperty("kid").GetString(), jwt.Kid);
    }

    [Fact]
    public async Task Token_de_outra_chave_e_recusado()
    {
        var outra = new RsaSecurityKey(RSA.Create(2048));
        var falso = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "gow-garage",
            Audience = "gow-garage-api",
            Expires = DateTime.UtcNow.AddHours(1),
            Claims = new Dictionary<string, object> { ["sub"] = "intruso", ["role"] = "admin" },
            SigningCredentials = new SigningCredentials(outra, SecurityAlgorithms.RsaSha256),
        });
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", falso);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task Me_exige_token()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("/api/auth/me")).StatusCode);

        var token = (await Logar("convidado", "convidado")).GetProperty("token").GetString();
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var r = await _http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var eu = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("convidado", eu.GetProperty("usuario").GetString());
        Assert.Equal("convidado", eu.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Senha_errada_401_e_bloqueio_apos_falhas()
    {
        for (var i = 0; i < 5; i++)
        {
            var r = await _http.PostAsJsonAsync("/api/auth/login", new { usuario = "grupo4", senha = "errada" });
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        }
        // 6ª tentativa (mesmo com a senha certa) cai no bloqueio
        var bloqueado = await _http.PostAsJsonAsync("/api/auth/login", new { usuario = "grupo4", senha = "grupo4" });
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueado.StatusCode);

        var inexistente = await _http.PostAsJsonAsync("/api/auth/login", new { usuario = "naoexiste", senha = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, inexistente.StatusCode);

        var vazio = await _http.PostAsJsonAsync("/api/auth/login", new { usuario = "", senha = "" });
        Assert.Equal(HttpStatusCode.BadRequest, vazio.StatusCode);
    }

    [Fact]
    public async Task Healthz_e_metrics_anonimos()
    {
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/healthz")).StatusCode);
        await Logar("grupo2", "grupo2");
        var metricas = await _http.GetStringAsync("/metrics");
        Assert.Contains("http_server_request_duration_seconds", metricas);
        Assert.Contains("gowgarage_portal_logins_total", metricas);
    }

    [Fact]
    public async Task Api_inexistente_e_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/nao-existe")).StatusCode);
    }
}
