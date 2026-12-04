// =============================================================================
// Gow Garage — PORTAL (namespace portal, caminho público "/")
//   - login: emite o JWT RS256 que todos os módulos validam (contrato §5)
//   - home e tela de login (front Vite em wwwroot)
//   - /healthz, /metrics (§7), logs JSON (§6)
//
// Configuração (env; no cluster: ConfigMap "plataforma" + Secrets montados):
//   Modulo=portal, Jwt__Issuer, Jwt__Audience, Jwt__PublicKeyPem (só conferência),
//   Jwt__PrivateKeyPath   (padrão /segredos/jwt/private.pem        — Secret jwt-signing)
//   Usuarios__Arquivo     (padrão /segredos/usuarios/usuarios.json — Secret portal-usuarios)
//   Jwt__ValidadeHoras (8), Login__LimitePorMinuto (60), Login__MaxFalhas (5), Login__BloqueioMinutos (5)
// Development: dev-keys/ e dev/usuarios.dev.json (ver appsettings.Development.json).
// =============================================================================
using System.Threading.RateLimiting;
using Api;
using Api.Assistente;
using Api.Auth;
using Api.Plataforma;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var modulo = config["Modulo"] ?? "portal";

builder.AdicionarLogs(modulo);

// ---- Chave do JWT e usuários ------------------------------------------------
var chave = ChaveJwt.Carregar(config, builder.Environment);
builder.Services.AddSingleton(chave);
builder.Services.AddSingleton<Usuarios>();
builder.Services.AddMemoryCache();
builder.Services.AddProblemDetails();

// ---- Validação do token (para /api/auth/me) — mesmas regras dos módulos -----
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = config["Jwt:Issuer"] ?? "gow-garage",
            ValidAudience = config["Jwt:Audience"] ?? "gow-garage-api",
            IssuerSigningKey = chave.Publica,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            NameClaimType = "sub",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });
builder.Services.AddAuthorization();

// ---- Proxy (Cloudflare -> Traefik): IP real do cliente para o rate limit ----
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear(); // só se chega no pod pelo Traefik (NetworkPolicy)
    o.KnownProxies.Clear();
    o.ForwardLimit = 2;        // cloudflared + Traefik
});

// ---- Rate limit do login: N requisições por minuto por IP ------------------
// (a plateia inteira pode sair pelo mesmo IP do Wi-Fi: limite generoso; o
//  bloqueio por senha errada é por usuário+IP, em AuthEndpoints)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsync("{\"erro\":\"Muitas tentativas de login. Aguarde um minuto.\"}", ct);
    };
    o.AddPolicy(AuthEndpoints.PoliticaLimiteLogin, ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = config.GetValue("Login:LimitePorMinuto", 60),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});

// ---- Assistente de IA (sidecar do pod) -------------------------------------
builder.AddAssistente();

// ---- Métricas -> /metrics (Prometheus) — mesmo padrão do template ----------
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService(modulo))
    .WithMetrics(m => m
        .AddMeter("Microsoft.AspNetCore.Hosting")      // http_server_request_duration_seconds
        .AddMeter("Microsoft.AspNetCore.Server.Kestrel")
        .AddMeter("System.Net.Http")
        .AddMeter("System.Runtime")
        .AddMeter(AuthEndpoints.Medidor.Name)          // gowgarage_portal_logins_total
        .AddPrometheusExporter());

var app = builder.Build();

if (!chave.ConfereCom(config["Jwt:PublicKeyPem"]))
    app.Logger.LogError(
        "Jwt__PublicKeyPem (ConfigMap plataforma) NÃO corresponde à chave privada do portal: " +
        "os módulos vão recusar os tokens. Regenere o ConfigMap a partir do Secret jwt-signing.");
app.Logger.LogInformation("Portal pronto: kid={Kid}, usuários={Quantidade}", chave.KeyId,
    app.Services.GetRequiredService<Usuarios>().Quantidade);

app.UseForwardedHeaders();
app.UsarLogDeRequisicoes();
app.UseExceptionHandler();
app.UseStatusCodePages();

// Cabeçalhos de segurança básicos
app.Use((ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "same-origin";
    return next(ctx);
});

// Front (build do Vite em wwwroot): /, /login, /assets/...
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        // HTML sempre revalida (deploy novo aparece na hora); assets têm hash no nome
        if (c.File.Name.EndsWith(".html"))
            c.Context.Response.Headers.CacheControl = "no-cache";
    },
});

// /<modulo>/... de módulo que ainda não está no ar -> página "em desenvolvimento" (503)
app.UsarPaginaEmDesenvolvimento();

app.UseRateLimiter();
app.UseAuthentication();
app.UsarUsuarioNosLogs();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok", modulo, pod = Environment.MachineName }));
app.MapPrometheusScrapingEndpoint("/metrics");
app.MapAuth();
app.MapAssistente();

// /api/... inexistente -> 404 (não o index.html)
app.MapFallback("/api/{**resto}", () => Results.NotFound());
app.MapFallbackToFile("/login", "login.html");
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
