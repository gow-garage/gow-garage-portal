// Endpoints de autenticação do portal (contrato §5):
//   POST /api/auth/login  {usuario, senha} -> {token, expiraEm, usuario:{usuario,nome,role,grupo}}
//   GET  /api/auth/me     (exige token)    -> {usuario,nome,role,grupo,expiraEm}
//   GET  /.well-known/jwks.json            -> chave pública (JWKS)
using System.Diagnostics.Metrics;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Api.Auth;

public sealed record LoginRequisicao(string? Usuario, string? Senha);
public sealed record UsuarioPublico(string Usuario, string Nome, string Role, string Grupo);
public sealed record LoginResposta(string Token, DateTimeOffset ExpiraEm, UsuarioPublico Usuario);

public static class AuthEndpoints
{
    public const string PoliticaLimiteLogin = "login";
    public static readonly Meter Medidor = new("GowGarage.Portal");
    private static readonly Counter<long> Logins =
        Medidor.CreateCounter<long>("gowgarage_portal_logins", description: "Tentativas de login no portal por resultado");

    public static void MapAuth(this WebApplication app)
    {
        app.MapPost("/api/auth/login", Login).RequireRateLimiting(PoliticaLimiteLogin).AllowAnonymous();
        app.MapGet("/api/auth/me", Eu).RequireAuthorization();
        app.MapGet("/.well-known/jwks.json", (ChaveJwt chave, HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "public, max-age=300";
            return Results.Json(chave.Jwks());
        }).AllowAnonymous();
    }

    private static IResult Login(
        [FromBody] LoginRequisicao? req,
        Usuarios usuarios,
        ChaveJwt chave,
        IConfiguration config,
        IMemoryCache cache,
        HttpContext ctx,
        ILogger<LoginRequisicao> log)
    {
        if (req is null || string.IsNullOrWhiteSpace(req.Usuario) || string.IsNullOrEmpty(req.Senha))
            return Results.BadRequest(new { erro = "Informe usuário e senha." });

        var login = req.Usuario.Trim().ToLowerInvariant();
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";

        // Bloqueio por tentativas erradas (usuário + IP): N falhas => espera X minutos
        var maxFalhas = config.GetValue("Login:MaxFalhas", 5);
        var bloqueio = TimeSpan.FromMinutes(config.GetValue("Login:BloqueioMinutos", 5));
        var chaveFalhas = $"falhas:{login}:{ip}";
        if (cache.TryGetValue(chaveFalhas, out int falhas) && falhas >= maxFalhas)
        {
            Logins.Add(1, new KeyValuePair<string, object?>("resultado", "bloqueado"));
            log.LogWarning("Login bloqueado por excesso de tentativas: {Login} de {Ip}", login, ip);
            return Results.Json(new { erro = "Muitas tentativas. Aguarde alguns minutos e tente de novo." },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var u = usuarios.Autenticar(login, req.Senha);
        if (u is null)
        {
            cache.Set(chaveFalhas, falhas + 1, bloqueio);
            Logins.Add(1, new KeyValuePair<string, object?>("resultado", "falha"));
            log.LogWarning("Login recusado: {Login} de {Ip}", login, ip);
            return Results.Json(new { erro = "Usuário ou senha inválidos." }, statusCode: StatusCodes.Status401Unauthorized);
        }
        cache.Remove(chaveFalhas);

        var agora = DateTime.UtcNow;
        var expira = agora.AddHours(config.GetValue("Jwt:ValidadeHoras", 8.0));
        var publico = new UsuarioPublico(u.Usuario, string.IsNullOrWhiteSpace(u.Nome) ? u.Usuario : u.Nome, u.Role, u.Grupo ?? "");

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = config["Jwt:Issuer"] ?? "gow-garage",
            Audience = config["Jwt:Audience"] ?? "gow-garage-api",
            IssuedAt = agora,
            NotBefore = agora,
            Expires = expira,
            SigningCredentials = new SigningCredentials(chave.Privada, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = publico.Usuario,
                ["name"] = publico.Nome,
                ["role"] = publico.Role,
                ["grupo"] = publico.Grupo,
                ["jti"] = Guid.NewGuid().ToString("N"),
            },
        });

        Logins.Add(1, new KeyValuePair<string, object?>("resultado", "ok"));
        log.LogInformation("Login ok: {Login} ({Role})", publico.Usuario, publico.Role);
        return Results.Ok(new LoginResposta(token, new DateTimeOffset(expira), publico));
    }

    private static IResult Eu(ClaimsPrincipal user)
    {
        var exp = user.FindFirst("exp")?.Value;
        return Results.Ok(new
        {
            usuario = user.FindFirst("sub")?.Value,
            nome = user.FindFirst("name")?.Value,
            role = user.FindFirst("role")?.Value,
            grupo = user.FindFirst("grupo")?.Value ?? "",
            expiraEm = long.TryParse(exp, out var s) ? DateTimeOffset.FromUnixTimeSeconds(s) : (DateTimeOffset?)null,
        });
    }
}
