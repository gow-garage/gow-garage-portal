// =============================================================================
// MCP "banco" do assistente: consultas SOMENTE LEITURA nos bancos dos módulos.
// Roda via stdio, iniciado pelo Claude Code (--mcp-config).
//
// Três camadas de proteção contra escrita:
//   1. usuário Postgres "leitura" (role pg_read_all_data: só SELECT)
//   2. toda consulta roda em BEGIN READ ONLY + ROLLBACK
//   3. uma instrução por chamada, timeout de 5 s e no máximo LIMITE_LINHAS linhas
//
// Conexões: arquivo JSON em $BANCOS_ARQUIVO (Secret assistente-bancos):
//   { "pecas": "postgresql://leitura:...@gow-garage-pecas-db-rw.pecas.svc:5432/app", ... }
// =============================================================================
import { readFileSync } from 'node:fs'
import { McpServer } from '@modelcontextprotocol/sdk/server/mcp.js'
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js'
import pg from 'pg'
import { z } from 'zod'

const LIMITE_LINHAS = 100
const TIMEOUT_MS = 5000

const DESCRICAO = {
  pecas: 'Peças: estoque (pecas), veículos (veiculos) e compatibilidade peça x veículo (aplicacoes)',
  servicos: 'Serviços: catálogo de mão de obra (servicos)',
  orcamentos: 'Orçamentos e ordens de serviço (orcamentos, orcamento_itens)',
  financeiro: 'Financeiro: contas a receber (recebimentos)',
}

const bancos = JSON.parse(readFileSync(process.env.BANCOS_ARQUIVO ?? '/segredos/bancos/bancos.json', 'utf8'))
const MODULOS = Object.keys(bancos)
const pools = Object.fromEntries(
  MODULOS.map((m) => [m, new pg.Pool({ connectionString: bancos[m], max: 2, connectionTimeoutMillis: 3000 })])
)

const texto = (t) => ({ content: [{ type: 'text', text: t }] })
const erro = (t) => ({ content: [{ type: 'text', text: t }], isError: true })

async function somenteLeitura(modulo, sql, params = []) {
  const cliente = await pools[modulo].connect()
  try {
    await cliente.query('BEGIN READ ONLY')
    await cliente.query(`SET LOCAL statement_timeout = ${TIMEOUT_MS}`)
    return await cliente.query(sql, params)
  } finally {
    await cliente.query('ROLLBACK').catch(() => {})
    cliente.release()
  }
}

const server = new McpServer({ name: 'banco', version: '1.0.0' })

server.registerTool(
  'listar_modulos',
  { description: 'Lista os módulos do Gow Garage que têm banco de dados e o que cada um guarda.' },
  async () => texto(MODULOS.map((m) => `- ${m}: ${DESCRICAO[m] ?? ''}`).join('\n'))
)

server.registerTool(
  'listar_tabelas',
  {
    description: 'Mostra as tabelas e colunas (com tipos) do banco de um módulo. Use antes de escrever uma consulta.',
    inputSchema: { modulo: z.enum(MODULOS) },
  },
  async ({ modulo }) => {
    try {
      const r = await somenteLeitura(
        modulo,
        `select table_name, column_name, data_type
           from information_schema.columns
          where table_schema = 'public'
          order by table_name, ordinal_position`
      )
      const tabelas = {}
      for (const l of r.rows) (tabelas[l.table_name] ??= []).push(`${l.column_name} ${l.data_type}`)
      const linhas = Object.entries(tabelas).map(([t, cols]) => `${t}(${cols.join(', ')})`)
      return texto(linhas.length ? linhas.join('\n') : 'Nenhuma tabela.')
    } catch (e) {
      return erro(`Falha ao ler o banco de ${modulo}: ${e.message}`)
    }
  }
)

server.registerTool(
  'consultar',
  {
    description:
      `Executa UMA consulta SELECT (PostgreSQL) no banco de um módulo, somente leitura. ` +
      `Retorna no máximo ${LIMITE_LINHAS} linhas em JSON; use LIMIT, filtros e agregações (count, sum) ` +
      `em vez de trazer tudo. Não há joins entre módulos: cada módulo tem seu próprio banco.`,
    inputSchema: { modulo: z.enum(MODULOS), sql: z.string().min(1).max(4000) },
  },
  async ({ modulo, sql }) => {
    const limpo = sql.trim().replace(/;\s*$/, '')
    if (limpo.includes(';')) return erro('Envie uma única instrução por chamada.')
    if (!/^(select|with)\b/i.test(limpo)) return erro('Somente consultas SELECT (ou WITH ... SELECT).')
    try {
      const r = await somenteLeitura(modulo, limpo)
      const linhas = r.rows.slice(0, LIMITE_LINHAS)
      const extra = r.rows.length > LIMITE_LINHAS ? `\n(${r.rows.length - LIMITE_LINHAS} linhas omitidas; refine a consulta)` : ''
      return texto(JSON.stringify(linhas) + extra)
    } catch (e) {
      return erro(`Erro do PostgreSQL: ${e.message}`)
    }
  }
)

await server.connect(new StdioServerTransport())
