// Chave RSA do portal: assina os JWT (RS256) e publica a parte pública (JWKS).
//
// Cluster: Secret "jwt-signing" montado em /segredos/jwt -> Jwt__PrivateKeyPath
//          (padrão /segredos/jwt/private.pem).
// Development: dev-keys/dev-private.pem (par de chaves de DEV, público no Git,
//          o MESMO do template dos grupos — NUNCA usado no cluster).
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Api.Auth;

public sealed class ChaveJwt
{
    public RsaSecurityKey Privada { get; }
    public RsaSecurityKey Publica { get; }
    public string KeyId { get; }
    public string PublicaPem { get; }

    public ChaveJwt(string privadaPem)
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(privadaPem);
        if (rsa.KeySize < 2048)
            throw new InvalidOperationException($"Chave RSA de {rsa.KeySize} bits: use pelo menos 2048.");

        var parametrosPublicos = rsa.ExportParameters(false);
        var rsaPublica = RSA.Create();
        rsaPublica.ImportParameters(parametrosPublicos);

        // kid = thumbprint RFC 7638 da chave pública (estável enquanto a chave não muda)
        KeyId = Base64UrlEncoder.Encode(new RsaSecurityKey(parametrosPublicos).ComputeJwkThumbprint());
        Privada = new RsaSecurityKey(rsa) { KeyId = KeyId };
        Publica = new RsaSecurityKey(rsaPublica) { KeyId = KeyId };
        PublicaPem = rsaPublica.ExportSubjectPublicKeyInfoPem();
    }

    /// <summary>Documento JWKS (GET /.well-known/jwks.json).</summary>
    public object Jwks()
    {
        var p = ((RSA)Publica.Rsa).ExportParameters(false);
        return new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    alg = SecurityAlgorithms.RsaSha256,
                    kid = KeyId,
                    n = Base64UrlEncoder.Encode(p.Modulus),
                    e = Base64UrlEncoder.Encode(p.Exponent),
                },
            },
        };
    }

    /// <summary>Carrega a chave privada do arquivo configurado (falha cedo se não existir).</summary>
    public static ChaveJwt Carregar(IConfiguration config, IHostEnvironment env)
    {
        var caminho = config["Jwt:PrivateKeyPath"] ?? "/segredos/jwt/private.pem";
        caminho = Path.GetFullPath(caminho, env.ContentRootPath);
        if (!File.Exists(caminho))
            throw new InvalidOperationException(
                $"Chave privada do JWT não encontrada em {caminho}. No cluster ela vem do Secret " +
                "'jwt-signing' (ver k8s/deployment.yaml); local: ASPNETCORE_ENVIRONMENT=Development.");
        return new ChaveJwt(File.ReadAllText(caminho));
    }

    /// <summary>A chave do ConfigMap (Jwt__PublicKeyPem) é a pública DESTA privada?</summary>
    public bool ConfereCom(string? publicaPem)
    {
        if (string.IsNullOrWhiteSpace(publicaPem)) return true;
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicaPem.Replace("\\n", "\n"));
            var a = rsa.ExportParameters(false);
            var b = ((RSA)Publica.Rsa).ExportParameters(false);
            return a.Modulus!.AsSpan().SequenceEqual(b.Modulus) && a.Exponent!.AsSpan().SequenceEqual(b.Exponent);
        }
        catch
        {
            return false;
        }
    }
}
