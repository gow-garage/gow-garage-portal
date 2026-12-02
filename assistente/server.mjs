// =============================================================================
// Assistente do Gow Garage — sidecar do pod do portal.
// Escuta SÓ em 127.0.0.1:8090: quem fala com ele é a API .NET do mesmo pod
// (que já validou o JWT e o perfil). A cada pergunta roda o Claude Code em modo
// não interativo (claude -p), sem ferramentas nativas (sem Bash, arquivos ou web),
// só com o MCP "banco" (consultas somente leitura).
//
// Autenticação do Claude Code (Secret assistente-claude, opcional):
//   ANTHROPIC_API_KEY        -> chave de API (produção; liga o modo --bare)
//   CLAUDE_CODE_OAUTH_TOKEN  -> token de `claude setup-token` (TESTE, só admin)
//
// Saída: NDJSON, uma linha por evento:
//   {"tipo":"texto","texto":"..."}            pedaço da resposta
//   {"tipo":"ferramenta","nome":"consultar","entrada":{...}}
//   {"tipo":"fim","duracaoMs":..,"custoUsd":..,"tokens":{..}}
//   {"tipo":"erro","mensagem":"..."}
// =============================================================================
import { spawn } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { createServer } from 'node:http'
import { fileURLToPath } from 'node:url'

const DIR = fileURLToPath(new URL('.', import.meta.url))
const PORTA = Number(process.env.PORTA ?? 8090)
const MODELO = process.env.ASSISTENTE_MODELO ?? 'claude-opus-5-5'
const MAX_SIMULTANEOS = Number(process.env.ASSISTENTE_MAX_SIMULTANEOS ?? 2)
const TIMEOUT_MS = Number(process.env.ASSISTENTE_TIMEOUT_MS ?? 120_000)
const MAX_MENSAGENS = 20
const MAX_CARACTERES = 4000

const PROMPT_SISTEMA = readFileSync(`${DIR}/prompt-sistema.md`, 'utf8')
const FERRAMENTAS = ['mcp__banco__listar_modulos', 'mcp__banco__listar_tabelas', 'mcp__banco__consultar']

const modoApiKey = () => Boolean(process.env.ANTHROPIC_API_KEY)
const autenticado = () => modoApiKey() || Boolean(process.env.CLAUDE_CODE_OAUTH_TOKEN)

let emAndamento = 0

function log(level, msg, extra = {}) {
  process.stdout.write(
    JSON.stringify({ ts: new Date().toISOString(), level, msg, modulo: 'portal', componente: 'assistente', ...extra }) + '\n'
  )
}

// Histórico vira um único prompt (sem sessão em disco: as 2 réplicas são independentes)
function montarPrompt(mensagens) {
  const historico = mensagens.slice(0, -1).map((m) => `${m.papel === 'usuario' ? 'Usuário' : 'Assistente'}: ${m.texto}`)
  const pergunta = mensagens.at(-1).texto
  return historico.length
    ? `Conversa até agora:\n${historico.join('\n\n')}\n\nNova mensagem do usuário:\n${pergunta}`
    : pergunta
}

function argumentos(usuario) {
  const args = [
    '-p',
    '--output-format', 'stream-json',
    '--verbose',
    '--include-partial-messages',
    '--model', MODELO,
    '--system-prompt', PROMPT_SISTEMA.replace('{{USUARIO}}', usuario || 'usuário'),
    '--tools', '',
    '--strict-mcp-config',
    '--mcp-config', `${DIR}/mcp.json`,
    '--permission-mode', 'dontAsk',
    '--setting-sources', '',
    '--disable-slash-commands',
    '--no-session-persistence',
    '--max-turns', '12',
    '--allowedTools', ...FERRAMENTAS,
  ]
  if (modoApiKey()) args.unshift('--bare') // --bare só aceita ANTHROPIC_API_KEY
  return args
}

function chat(req, res, corpo) {
  const { mensagens, usuario } = corpo
  if (!Array.isArray(mensagens) || mensagens.length === 0 || mensagens.length > MAX_MENSAGENS ||
      !mensagens.every((m) => (m.papel === 'usuario' || m.papel === 'assistente') &&
        typeof m.texto === 'string' && m.texto.length > 0 && m.texto.length <= MAX_CARACTERES) ||
      mensagens.at(-1).papel !== 'usuario') {
    return responderJson(res, 400, { erro: 'Mensagens inválidas.' })
  }
  if (!autenticado()) return responderJson(res, 503, { erro: 'Assistente sem credencial configurada.' })
  if (emAndamento >= MAX_SIMULTANEOS) return responderJson(res, 429, { erro: 'Assistente ocupado. Tente em instantes.' })

  emAndamento++
  const inicio = Date.now()
  res.writeHead(200, { 'Content-Type': 'application/x-ndjson; charset=utf-8', 'Cache-Control': 'no-cache' })
  const enviar = (ev) => res.write(JSON.stringify(ev) + '\n')

  const filho = spawn('claude', argumentos(usuario), {
    cwd: process.env.HOME,
    env: { ...process.env, DISABLE_AUTOUPDATER: '1', CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC: '1' },
    stdio: ['pipe', 'pipe', 'pipe'],
  })
  filho.stdin.end(montarPrompt(mensagens))

  let fim = null
  let ferramentas = 0
  let stderr = ''
  let resto = ''
  const timer = setTimeout(() => filho.kill('SIGKILL'), TIMEOUT_MS)
  res.on('close', () => { if (filho.exitCode === null) filho.kill('SIGKILL') })

  filho.stderr.on('data', (d) => { stderr = (stderr + d).slice(-2000) })
  filho.stdout.on('data', (d) => {
    resto += d
    const linhas = resto.split('\n')
    resto = linhas.pop()
    for (const linha of linhas) {
      if (!linha.trim()) continue
      let ev
      try { ev = JSON.parse(linha) } catch { continue }
      if (ev.type === 'stream_event' && ev.event?.type === 'content_block_delta' && ev.event.delta?.type === 'text_delta') {
        enviar({ tipo: 'texto', texto: ev.event.delta.text })
      } else if (ev.type === 'assistant') {
        for (const b of ev.message?.content ?? []) {
          if (b.type === 'tool_use') {
            ferramentas++
            enviar({ tipo: 'ferramenta', nome: b.name.replace(/^mcp__banco__/, ''), entrada: b.input })
          }
        }
      } else if (ev.type === 'result') {
        fim = ev
      }
    }
  })

  filho.on('close', (codigo) => {
    clearTimeout(timer)
    emAndamento--
    const duracaoMs = Date.now() - inicio
    if (fim && !fim.is_error) {
      enviar({ tipo: 'fim', duracaoMs, custoUsd: fim.total_cost_usd, tokens: fim.usage })
      log('info', 'assistente respondeu', { user: usuario, durationMs: duracaoMs, ferramentas, custoUsd: fim.total_cost_usd })
    } else {
      const motivo = fim?.result || (duracaoMs >= TIMEOUT_MS ? 'tempo esgotado' : `claude saiu com código ${codigo}`)
      enviar({ tipo: 'erro', mensagem: 'Não consegui responder agora.' })
      log('error', 'assistente falhou', { user: usuario, durationMs: duracaoMs, motivo, stderr: stderr.trim().slice(-500) })
    }
    res.end()
  })
}

function responderJson(res, status, obj) {
  res.writeHead(status, { 'Content-Type': 'application/json' })
  res.end(JSON.stringify(obj))
}

createServer((req, res) => {
  if (req.method === 'GET' && req.url === '/healthz') {
    return responderJson(res, 200, { ok: true, autenticado: autenticado(), modo: modoApiKey() ? 'api-key' : 'assinatura-teste', modelo: MODELO })
  }
  if (req.method === 'POST' && req.url === '/chat') {
    let corpo = ''
    req.on('data', (d) => {
      corpo += d
      if (corpo.length > 128_000) req.destroy()
    })
    req.on('end', () => {
      let json
      try { json = JSON.parse(corpo) } catch { return responderJson(res, 400, { erro: 'JSON inválido.' }) }
      chat(req, res, json)
    })
    return
  }
  responderJson(res, 404, { erro: 'não encontrado' })
}).listen(PORTA, '127.0.0.1', () => log('info', `assistente ouvindo em 127.0.0.1:${PORTA}`, { modelo: MODELO, autenticado: autenticado() }))
