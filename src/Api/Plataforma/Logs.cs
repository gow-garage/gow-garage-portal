// PLATAFORMA — CÓPIA de template-grupo/src/Api/Plataforma/Logs.cs (manter as duas iguais;
// unificar num pacote/lib depois). Padrão de logs do contrato §6.
// {"ts":...,"level":...,"msg":...,"modulo":...,"traceId":...,"user":...,
//  "method":...,"path":...,"route":...,"status":...,"durationMs":...,"exception":...}
using Microsoft.AspNetCore.Routing;
using Serilog;
using Serilog.Context;
using Serilog.Events;
using Serilog.Templates;

namespace Api.Plataforma;

internal static class Logs
{
    private const string Formato =
        "{ {ts: ToString(UtcDateTime(@t), 'yyyy-MM-ddTHH:mm:ss.fffZ'), level: @l, msg: @m, " +
        "modulo: Modulo, traceId: @tr, user: User, " +
        "method: RequestMethod, path: RequestPath, route: Route, status: StatusCode, " +
        "durationMs: Round(Elapsed, 1), exception: @x} }\n";

    public static void AdicionarLogs(this WebApplicationBuilder builder, string modulo)
    {
        builder.Services.AddSerilog(log => log
            .MinimumLevel.Information()
            // Sem o "falatório" do framework: só avisos e erros
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Modulo", modulo)
            .WriteTo.Console(new ExpressionTemplate(Formato)));
    }

    // Uma linha por requisição: "HTTP GET /api/pecas 200 12ms" (exceto /healthz e /metrics)
    public static void UsarLogDeRequisicoes(this WebApplication app)
    {
        app.UseSerilogRequestLogging(o =>
        {
            o.MessageTemplate = "HTTP {RequestMethod} {RequestPath} {StatusCode} {Elapsed:0}ms";
            o.GetLevel = (ctx, _, ex) =>
                Ignorar(ctx.Request.Path) ? LogEventLevel.Verbose            // abaixo do mínimo = não sai
                : ex is not null || ctx.Response.StatusCode >= 500 ? LogEventLevel.Error
                : LogEventLevel.Information;
            o.EnrichDiagnosticContext = (diag, ctx) =>
            {
                if (ctx.GetEndpoint() is RouteEndpoint rota && rota.RoutePattern.RawText is { } padrao)
                    diag.Set("Route", "/" + padrao.TrimStart('/'));
                if (ctx.User.FindFirst("sub")?.Value is { } login)
                    diag.Set("User", login);
            };
        });
    }

    // Logs escritos durante a requisição levam o usuário logado ("user")
    public static void UsarUsuarioNosLogs(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            var login = ctx.User.FindFirst("sub")?.Value;
            if (login is null) { await next(ctx); return; }
            using (LogContext.PushProperty("User", login))
                await next(ctx);
        });
    }

    private static bool Ignorar(PathString caminho) =>
        caminho.StartsWithSegments("/healthz") || caminho.StartsWithSegments("/metrics");
}
