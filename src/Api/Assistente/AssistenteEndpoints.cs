// =============================================================================
// Assistente de IA da home — a API só valida e repassa; quem conversa com o
// Claude é o sidecar "assistente" do mesmo pod (127.0.0.1:8090, ver assistente/).
//   GET  /api/assistente/status  -> o assistente está disponível?
//   POST /api/assistente/chat    -> { mensagens: [{ papel, texto }] } ; resposta NDJSON em streaming
// EM TESTE: só o perfil admin (Assistente__Roles para liberar a outros perfis).
// =============================================================================
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace Api.Assistente;

public static class AssistenteEndpoints
{
    public const string PoliticaLimite = "assistente";
    const string Cliente = "assistente";
    const long MaxCorpo = 128 * 1024;

    public static void AddAssistente(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        builder.Services.AddHttpClient(Cliente, c =>
        {
            c.BaseAddress = new Uri(config["Assistente:Url"] ?? "http://127.0.0.1:8090");
            c.Timeout = TimeSpan.FromMinutes(3);
        });
        builder.Services.AddRateLimiter(o => o.AddPolicy(PoliticaLimite, ctx =>
            RateLimitPartition.GetFixedWindowLimiter(
                ctx.User.Identity?.Name ?? "?",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = config.GetValue("Assistente:LimitePorMinuto", 10),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                })));
    }

    public static void MapAssistente(this WebApplication app)
    {
        var roles = (app.Configuration["Assistente:Roles"] ?? "admin")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var grupo = app.MapGroup("/api/assistente").RequireAuthorization(p => p.RequireRole(roles));
        grupo.MapGet("/status", Status);
        grupo.MapPost("/chat", Chat).RequireRateLimiting(PoliticaLimite);
    }

    static async Task<IResult> Status(IHttpClientFactory fabrica, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var json = await fabrica.CreateClient(Cliente).GetStringAsync("/healthz", cts.Token);
            return Results.Content(json, "application/json");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return Results.Ok(new { ok = false, autenticado = false });
        }
    }

    static async Task Chat(HttpContext ctx, IHttpClientFactory fabrica, ILoggerFactory logs)
    {
        if (ctx.Request.ContentLength is > MaxCorpo)
        {
            ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        // Corpo do front + quem está perguntando (o sidecar não vê o JWT)
        var corpo = await System.Text.Json.JsonSerializer.DeserializeAsync<Dictionary<string, object>>(
            ctx.Request.Body, cancellationToken: ctx.RequestAborted) ?? [];
        corpo["usuario"] = ctx.User.FindFirstValue("name") ?? ctx.User.Identity?.Name ?? "usuário";

        using var req = new HttpRequestMessage(HttpMethod.Post, "/chat") { Content = JsonContent.Create(corpo) };
        HttpResponseMessage resp;
        try
        {
            resp = await fabrica.CreateClient(Cliente).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
        }
        catch (HttpRequestException e)
        {
            logs.CreateLogger("Assistente").LogError(e, "Sidecar do assistente indisponível");
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await ctx.Response.WriteAsJsonAsync(new { erro = "Assistente indisponível no momento." });
            return;
        }

        using (resp)
        {
            ctx.Response.StatusCode = (int)resp.StatusCode;
            ctx.Response.ContentType = resp.Content.Headers.ContentType?.ToString() ?? "application/x-ndjson";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            await using var origem = await resp.Content.ReadAsStreamAsync(ctx.RequestAborted);
            var buffer = new byte[8192];
            int lidos;
            while ((lidos = await origem.ReadAsync(buffer, ctx.RequestAborted)) > 0)
            {
                await ctx.Response.Body.WriteAsync(buffer.AsMemory(0, lidos), ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            }
        }
    }
}
