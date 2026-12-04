using System.Text.RegularExpressions;

namespace Api;

/// <summary>
/// Página "em desenvolvimento" para módulos que ainda não estão no ar.
///
/// Dois casos levam o pedido /&lt;modulo&gt;/... até aqui:
/// 1. O módulo ainda não tem Service: o Traefik descarta a rota dele e o pedido cai na
///    rota "/" do portal. Este middleware responde 503 com a página (em vez da home).
/// 2. O Service existe mas nenhum pod está pronto (deploy subindo ou quebrado): o Traefik
///    devolveria 503 puro; o middleware "errors" (portal-em-desenvolvimento, k8s/) busca
///    /em-desenvolvimento.html aqui e mantém o status original.
///
/// Qualquer /&lt;nome&gt;/ que não seja rota do portal conta como módulo — assim um módulo
/// criado pelo Backstage já tem a página sem reiniciar o portal.
/// </summary>
public static partial class EmDesenvolvimento
{
    public const string Pagina = "em-desenvolvimento.html";

    // Primeiros segmentos que são do próprio portal
    static readonly HashSet<string> Reservados =
        ["api", "assets", "src", "login", "healthz", "metrics", "node_modules"];

    [GeneratedRegex("^/([a-z][a-z0-9]{2,19})(/.*)?$")]
    private static partial Regex Caminho();

    public static IApplicationBuilder UsarPaginaEmDesenvolvimento(this WebApplication app)
    {
        // Módulos conhecidos (ConfigMap plataforma: Servicos__<Modulo>) — só para /<modulo> sem barra
        var conhecidos = app.Configuration.GetSection("Servicos").GetChildren()
            .Select(c => c.Key.ToLowerInvariant()).ToHashSet();
        var arquivo = app.Environment.WebRootFileProvider.GetFileInfo(Pagina);

        return app.Use(async (ctx, next) =>
        {
            var caminho = ctx.Request.Path.Value ?? "/";
            var m = Caminho().Match(caminho);
            if (!m.Success || Reservados.Contains(m.Groups[1].Value))
            {
                await next(ctx);
                return;
            }

            var modulo = m.Groups[1].Value;
            var resto = m.Groups[2].Value;

            // /pecas -> /pecas/ (o que o Traefik faria se o módulo estivesse no ar)
            if (resto == "")
            {
                if (!conhecidos.Contains(modulo)) { await next(ctx); return; }
                ctx.Response.Redirect($"/{modulo}/{ctx.Request.QueryString}", permanent: false, preserveMethod: true);
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ctx.Response.Headers.RetryAfter = "300";
            ctx.Response.Headers.CacheControl = "no-store";

            // Chamadas de API (front ou outro módulo): JSON, não HTML
            var leitura = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method);
            var querHtml = leitura && ctx.Request.Headers.Accept.ToString().Contains("text/html");
            if (resto.StartsWith("/api/") || !querHtml || !arquivo.Exists)
            {
                await Results.Problem(
                    title: "Módulo em desenvolvimento",
                    detail: $"O módulo '{modulo}' ainda não está disponível.",
                    statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(ctx);
                return;
            }

            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.SendFileAsync(arquivo);
        });
    }
}
