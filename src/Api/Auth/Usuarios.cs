// Usuários do portal: JSON com hash BCrypt (contrato §5).
//
// Cluster: Secret "portal-usuarios" montado em /segredos/usuarios -> Usuarios__Arquivo
//          (padrão /segredos/usuarios/usuarios.json).
// Formato:
//   [ { "usuario": "admin", "nome": "Administrador", "role": "admin",
//       "grupo": "", "senhaHash": "$2b$10$..." }, ... ]
// (também aceita { "usuarios": [ ... ] }). O arquivo é relido quando muda —
// atualizar o Secret não exige reiniciar o pod (o kubelet atualiza em ~1 min).
using System.Text.Json;

namespace Api.Auth;

public sealed record UsuarioCadastro
{
    public string Usuario { get; init; } = "";
    public string Nome { get; init; } = "";
    public string Role { get; init; } = "convidado";
    public string? Grupo { get; init; }
    public string SenhaHash { get; init; } = "";
}

public sealed class Usuarios(IConfiguration config, IHostEnvironment env, ILogger<Usuarios> log)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // Hash "isca": compara mesmo quando o usuário não existe (tempo de resposta igual)
    private const string HashIsca = "$2b$10$l/sfuhi78Na2lG6ZsogS1.ps0NFIKWyp.PpEhFdcMmlvR67pKgMN.";

    private readonly Lock _trava = new();
    private Dictionary<string, UsuarioCadastro> _cache = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lidoEm = DateTime.MinValue;

    public string Caminho { get; } =
        Path.GetFullPath(config["Usuarios:Arquivo"] ?? "/segredos/usuarios/usuarios.json", env.ContentRootPath);

    public int Quantidade => Todos().Count;

    private Dictionary<string, UsuarioCadastro> Todos()
    {
        var modificado = File.Exists(Caminho) ? File.GetLastWriteTimeUtc(Caminho) : DateTime.MinValue;
        lock (_trava)
        {
            if (modificado == _lidoEm) return _cache;
            if (modificado == DateTime.MinValue)
            {
                log.LogError("Arquivo de usuários não encontrado: {Arquivo}", Caminho);
                _cache = new(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                _cache = Ler(File.ReadAllText(Caminho))
                    .Where(u => !string.IsNullOrWhiteSpace(u.Usuario) && !string.IsNullOrWhiteSpace(u.SenhaHash))
                    .ToDictionary(u => u.Usuario.Trim(), StringComparer.OrdinalIgnoreCase);
                log.LogInformation("Usuários carregados: {Quantidade} de {Arquivo}", _cache.Count, Caminho);
            }
            _lidoEm = modificado;
            return _cache;
        }
    }

    private static List<UsuarioCadastro> Ler(string conteudo)
    {
        using var doc = JsonDocument.Parse(conteudo, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var lista = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("usuarios", out var dentro)
            ? dentro
            : doc.RootElement;
        return lista.Deserialize<List<UsuarioCadastro>>(Json) ?? [];
    }

    /// <summary>Usuário se login e senha conferem; senão null.</summary>
    public UsuarioCadastro? Autenticar(string login, string senha)
    {
        Todos().TryGetValue(login.Trim(), out var u);
        bool ok;
        try
        {
            ok = BCrypt.Net.BCrypt.Verify(senha, u?.SenhaHash ?? HashIsca);
        }
        catch (Exception ex) // hash malformado no Secret
        {
            log.LogError(ex, "Hash BCrypt inválido para o usuário {Login}", login);
            ok = false;
        }
        return ok && u is not null ? u : null;
    }
}
