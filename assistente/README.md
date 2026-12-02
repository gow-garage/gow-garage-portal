# Assistente de IA do portal (sidecar)

Chat da home que ajuda a usar o Gow Garage e responde com dados reais dos bancos.
Roda como **segundo container do pod do portal**:

```
navegador ──► API .NET (valida JWT + perfil) ──► 127.0.0.1:8090 sidecar ──► claude -p
                                                                              └─► MCP "banco" ──► Postgres (usuário leitura)
```

- **Claude Code** (npm `@anthropic-ai/claude-code`, versão fixa no `package.json`) em modo não
  interativo, **sem ferramentas nativas** (`--tools ""`: sem Bash, arquivos ou web), só com o MCP
  `banco` (`--strict-mcp-config`, `--allowedTools mcp__banco__*`).
- **MCP `banco`** (`mcp-banco.mjs`): `listar_modulos`, `listar_tabelas`, `consultar`. Somente
  leitura em três camadas: usuário `leitura` (`pg_read_all_data`), `BEGIN READ ONLY` e uma
  instrução `SELECT` por chamada, timeout 5 s, até 100 linhas.
- O sidecar **não monta a chave privada do JWT** e só escuta em `127.0.0.1`.
- Sem sessão em disco: o histórico vai no próprio pedido (as 2 réplicas são independentes).
- Prompt de sistema: `prompt-sistema.md`.

## Credencial

Secret **`assistente-claude`** no namespace `portal`, **criado fora do Git** (o repo é público).
Sem ele o chat aparece como "aguardando credencial".

### Teste (assinatura, só o perfil admin)
Na sua máquina, com o Claude Code logado na sua conta:
```bash
claude setup-token                       # gera um token de longa duração
# copie o token para o arquivo (sem colar em chat nenhum):
nano ~/Cowork/Gow/gow-academy-k8s/2-plataforma/segredos/claude-oauth-token
chmod 600 ~/Cowork/Gow/gow-academy-k8s/2-plataforma/segredos/claude-oauth-token

export KUBECONFIG=~/.kube/gow-academy
kubectl -n portal create secret generic assistente-claude \
  --from-file=CLAUDE_CODE_OAUTH_TOKEN=$HOME/Cowork/Gow/gow-academy-k8s/2-plataforma/segredos/claude-oauth-token
kubectl -n portal rollout restart deploy/gow-garage-portal-api
```

> A assinatura é **só para o seu teste**. Antes de liberar o chat para outros usuários
> (`Assistente__Roles`), troque pela chave de API.

### Produção (chave de API)
```bash
kubectl -n portal create secret generic assistente-claude \
  --from-file=ANTHROPIC_API_KEY=$HOME/Cowork/Gow/gow-academy-k8s/2-plataforma/segredos/anthropic-api-key \
  --dry-run=client -o yaml | kubectl apply -f -
kubectl -n portal rollout restart deploy/gow-garage-portal-api
```
Com `ANTHROPIC_API_KEY` o sidecar liga o modo `--bare` sozinho (mais enxuto; não lê OAuth).

## Configuração (env)

| Onde | Variável | Padrão |
|---|---|---|
| sidecar | `ASSISTENTE_MODELO` | `claude-opus-5-5` (no `k8s/deployment.yaml`) |
| sidecar | `ASSISTENTE_MAX_SIMULTANEOS` | `2` por pod (acima disso: 429) |
| sidecar | `ASSISTENTE_TIMEOUT_MS` | `120000` |
| API | `Assistente__Roles` | `admin` (ex.: `admin,grupo`) |
| API | `Assistente__LimitePorMinuto` | `10` perguntas por usuário |

## Logs

Uma linha JSON por resposta (`componente: assistente`, `user`, `durationMs`, `ferramentas`,
`custoUsd`) — **sem o texto das conversas**. No Loki: `{namespace="portal", container="assistente"}`.
