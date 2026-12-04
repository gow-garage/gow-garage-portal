# gow-garage-portal

Portal do **Gow Garage**. Fica no namespace `portal`, no caminho público `/`.

- **Login:** emite o JWT RS256 que todos os módulos validam (contrato §5).
- **Home:** tela do produto (entregável do cliente): saudação, atalhos, módulos e o fluxo da oficina. **Sem status técnico** — a saúde dos módulos é acompanhada no Grafana (dashboard `gow-garage-geral`, no telão).
- **JWKS:** publica a chave pública.

A entrega segue o mesmo padrão dos grupos: push na `main` → GitHub Actions → imagem
`ghcr.io/<owner>/gow-garage-portal:<sha>` → `newTag` em `k8s/kustomization.yaml` → Argo CD.

```
frontend/            Vite: index.html (home, dentro do <gow-garage-shell>) e login.html
src/Api/             API .NET 10 (minimal API)
  Auth/              ChaveJwt (RS256 + JWKS), Usuarios (JSON + BCrypt), AuthEndpoints
  Plataforma/Logs.cs cópia do template dos grupos (logs §6)
tests/Api.Testes/    xUnit: login, /me, JWKS, token valida com a chave pública
k8s/                 kustomization, Deployment, Service "gow-garage-portal-api" e Ingress "/"
dev-keys/            par de chaves SÓ DE DEV (o mesmo do template dos grupos)
dev/usuarios.dev.json usuários SÓ DE DEV
scripts/build-imagem-local.sh   builda a imagem no monorepo (sem push)
```

## Endpoints

| Método e caminho | Auth | Resposta |
|---|---|---|
| `POST /api/auth/login` `{usuario, senha}` | anônimo, com rate limit | `200 {token, expiraEm, usuario:{usuario,nome,role,grupo}}` · `401 {erro}` · `400` sem campos · `429` excesso de tentativas |
| `GET /api/auth/me` | Bearer | `{usuario, nome, role, grupo, expiraEm}` |
| `GET /.well-known/jwks.json` | anônimo | `{keys:[{kty:"RSA", use:"sig", alg:"RS256", kid, n, e}]}` |
| `GET /healthz` | anônimo | `{status:"ok", modulo:"portal", pod}` |
| `GET /metrics` | anônimo | Prometheus (`http_server_request_duration_seconds`, runtime, `gowgarage_portal_logins_total{resultado}`) |
| `GET /`, `/login` | anônimo | Front |

**JWT:** RS256, `iss=gow-garage`, `aud=gow-garage-api`, validade de 8 h, claims `sub`,
`name`, `role` (`admin`, `grupo` ou `convidado`), `grupo` (vazio quando não se aplica) e `jti`.
O header leva `kid`, o thumbprint RFC 7638 da chave pública. Os módulos validam com o PEM do
ConfigMap, que não tem `kid`, e isso funciona: está coberto por teste.

**Rate limit:** duas camadas.
- 60 logins por minuto por IP (`Login__LimitePorMinuto`). É um valor alto porque a plateia inteira pode sair pelo mesmo IP do Wi-Fi.
- Bloqueio de 5 minutos depois de 5 senhas erradas para o mesmo usuário e IP (`Login__MaxFalhas`, `Login__BloqueioMinutos`).

## Configuração

| Variável | Padrão | Origem no cluster |
|---|---|---|
| `Jwt__PrivateKeyPath` | `/segredos/jwt/private.pem` | Secret `jwt-signing` (chave `private.pem`, PKCS#8) |
| `Usuarios__Arquivo` | `/segredos/usuarios/usuarios.json` | Secret `portal-usuarios` (chave `usuarios.json`) |
| `Jwt__Issuer`, `Jwt__Audience` | `gow-garage`, `gow-garage-api` | ConfigMap `plataforma` |
| `Jwt__PublicKeyPem` | — | ConfigMap `plataforma`. Serve só para conferência: se não bater com a privada, o portal loga **Error** ao subir |
| `Jwt__ValidadeHoras` | `8` | — |
| `Modulo` | `portal` | Deployment |

Formato do `usuarios.json`, gerado por `2-plataforma/criar-modulos.sh`:

```json
[{"usuario":"admin","nome":"Administrador","role":"admin","grupo":"","senhaHash":"$2b$10$..."}]
```

O formato `{"usuarios":[...]}` também é aceito. Hashes `$2a$`, `$2b$` e `$2y$` funcionam.
O portal relê o arquivo quando ele muda: depois de atualizar o Secret, basta esperar cerca de 1 min, sem restart.

## Desenvolvimento local

Em `Development`, o portal usa `dev-keys/dev-private.pem` e `dev/usuarios.dev.json`.
**Esses arquivos são só de DEV, públicos no Git e NUNCA usados no cluster.**

| Usuário (DEV) | Senha (DEV) | role / grupo |
|---|---|---|
| `admin` | `admin` | admin |
| `grupo1` … `grupo4` | igual ao usuário | grupo / pecas, servicos, orcamentos, financeiro |
| `convidado` | `convidado` | convidado |

A chave de dev é a mesma do template dos grupos. Um token emitido pelo portal local vale
nas APIs dos módulos rodando em Development.

```bash
# API (porta 8080)
podman run --rm -it -p 8080:8080 -v "$PWD":/w:Z -w /w/src/Api \
  -e ASPNETCORE_ENVIRONMENT=Development mcr.microsoft.com/dotnet/sdk:10.0 dotnet run --no-launch-profile --urls http://0.0.0.0:8080

# Front (porta 5173, proxy de /api para a API). Roda a partir de 3-grupos/ por causa do file:../../ui-lib
cd .. && podman run --rm -it -p 5173:5173 -v "$PWD":/w:Z -w /w/portal/frontend \
  -e API_URL=http://host.containers.internal:8080 node:22 sh -c "npm i && npx vite --host"

# Testes (xUnit)
podman run --rm -v "$PWD":/w:Z -w /w mcr.microsoft.com/dotnet/sdk:10.0 dotnet test Portal.sln

# Imagem local, sem push (usa ../ui-lib)
./scripts/build-imagem-local.sh
```

## Kubernetes (`k8s/`)

- **Deployment `gow-garage-portal-api`** (pods `gow-garage-portal-api-*`): 2 réplicas, labels `app.kubernetes.io/name: api` e `app.kubernetes.io/part-of: gow-garage`, porta nomeada `http` e probes em `/healthz`. Lê `envFrom` do ConfigMap `plataforma` e monta os Secrets `jwt-signing` e `portal-usuarios` em `/segredos/...` (modo 0440 e `fsGroup` 1654). Roda como não-root (UID 1654) com root filesystem read-only.
- **Service `gow-garage-portal-api`:** porta 80 → `http` (8080).
- **Ingress `api`:** caminho `/` nos dois hosts, `${PUBLIC_HOST}` e `${GARAGE_HOST}`, com `router.priority: "1"`. O Traefik já prioriza a regra mais longa, então `/pecas` vence `/`. A prioridade 1 só garante isso explicitamente.

Os placeholders são preenchidos ao gerar o repo, igual ao template dos grupos. Os valores vêm de `1-cluster/scripts-manuais/config.env`:

| Placeholder | Valor |
|---|---|
| `${PUBLIC_HOST}` | `garage.gowsolucoes.dev` |
| `${GARAGE_HOST}` | `garage.${DOMAIN}` = `garage.172.17.1.45.nip.io` |
| `${IMAGEM}` | `ghcr.io/${GITHUB_OWNER}/gow-garage-portal` |

```bash
source ../../1-cluster/scripts-manuais/config.env
export GARAGE_HOST="garage.${DOMAIN}" IMAGEM="ghcr.io/${GITHUB_OWNER}/gow-garage-portal"
for f in k8s/*.yaml; do envsubst '${PUBLIC_HOST} ${GARAGE_HOST} ${IMAGEM}' < "$f" > "$f.tmp" && mv "$f.tmp" "$f"; done
```

O Argo CD só sincroniza se existir o AppProject `portal`, criado pela plataforma.

### Página "em desenvolvimento" (módulo que ainda não está no ar)
`/<modulo>/` mostra **"<Módulo> — em desenvolvimento"** (status 503, dentro do shell, com o que o
módulo vai ter e "Voltar ao início"), nos dois casos em que o módulo não responde:

| Situação | Quem responde |
|---|---|
| Módulo **sem Service** (repo só com o Ingress, ou ainda sem repo) | O Traefik descarta a rota do módulo e o pedido cai no portal: `src/Api/EmDesenvolvimento.cs` |
| Service **sem pod pronto** (subindo, CrashLoop) | Middleware `errors` `portal-em-desenvolvimento` (`k8s/em-desenvolvimento.yaml`), referenciado no Ingress de cada módulo; troca 502/503/504 pela página |

Chamadas de API (`/<modulo>/api/...` ou sem `Accept: text/html`) recebem 503 em JSON (problem details).
Nome e descrição vêm de `frontend/src/modulos.js`; módulo que não está lá (ex.: criado pelo
Backstage) aparece com o nome do caminho.

## Publicar (repo `gow-garage-portal`)

1. Publique antes a lib `gow-garage-ui` com a tag `v1.0.0` (ver `../ui-lib/README.md`).
2. Copie esta pasta para o repo novo e preencha os placeholders de `k8s/`, como mostrado acima.
3. Em `frontend/package.json`, troque a dependência de dev pela tag publicada:
   ```diff
   - "gow-garage-ui": "file:../../ui-lib"
   + "gow-garage-ui": "github:<owner>/gow-garage-ui#v1.0.1"
   ```
   Depois rode `npm install` e faça commit do `package-lock.json`, removendo a linha dele do `.gitignore`.
4. Faça push na `main`. O workflow `release` publica a imagem e atualiza o `newTag`.
5. Deixe o pacote `gow-garage-portal` **público** no GHCR, porque o cluster baixa a imagem sem senha.
