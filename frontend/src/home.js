import { usuario } from 'gow-garage-ui'
import './portal.css'

const MODULOS = [
  {
    id: 'pecas',
    nome: 'Peças',
    grupo: 'Grupo 1',
    desc: 'Estoque da oficina: cadastro, preço de custo e venda, aplicação por veículo e alerta de estoque baixo.',
    icone: '<circle cx="12" cy="12" r="3"/><path d="M12 2.5v3M12 18.5v3M2.5 12h3M18.5 12h3M5.3 5.3l2.1 2.1M16.6 16.6l2.1 2.1M5.3 18.7l2.1-2.1M16.6 7.4l2.1-2.1"/>',
  },
  {
    id: 'servicos',
    nome: 'Serviços',
    grupo: 'Grupo 2',
    desc: 'Catálogo de mão de obra por categoria — motor, freios, suspensão, elétrica — com tempo e valor.',
    icone: '<path d="M14.5 6.5a4 4 0 0 0-5.2 5.2L3.5 17.5l3 3 5.8-5.8a4 4 0 0 0 5.2-5.2l-2.6 2.6-2.4-.6-.6-2.4z"/>',
  },
  {
    id: 'orcamentos',
    nome: 'Orçamentos e OS',
    grupo: 'Grupo 3',
    desc: 'O coração da oficina: cliente, veículo, itens de peças e serviços, aprovação e ordem de serviço.',
    icone: '<path d="M7 3h7l4 4v14H7z"/><path d="M14 3v4h4"/><path d="M9.5 12h6M9.5 15.5h6M9.5 8.5h2"/>',
  },
  {
    id: 'financeiro',
    nome: 'Financeiro',
    grupo: 'Grupo 4',
    desc: 'Contas a receber: lançamentos, baixa de pagamento e o resumo do mês (recebido, pendente, vencido).',
    icone: '<rect x="3" y="6" width="18" height="12" rx="2"/><circle cx="12" cy="12" r="2.5"/><path d="M6.5 9.5v5M17.5 9.5v5"/>',
  },
]

const INTERVALO_MS = 10_000
const TIMEOUT_MS = 4_000

const u = usuario()
if (u) document.querySelector('#nome').textContent = u.nome.split(/\s+/)[0]

const area = document.querySelector('#modulos')
area.innerHTML = MODULOS.map(
  (m) => `
  <article class="modulo" id="m-${m.id}" data-status="verificando">
    <div class="modulo-topo">
      <span class="modulo-icone"><svg viewBox="0 0 24 24" width="26" height="26" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${m.icone}</svg></span>
      <span class="status" role="status"><span class="ponto"></span><span class="status-texto">verificando</span></span>
    </div>
    <h3>${m.nome}</h3>
    <p class="modulo-grupo">${m.grupo} · <code>/${m.id}/</code></p>
    <p class="modulo-desc">${m.desc}</p>
    <div class="modulo-rodape">
      <span class="detalhe gg-texto-suave"></span>
      <a class="gg-btn gg-btn-pequeno" href="/${m.id}/">Abrir</a>
    </div>
  </article>`
).join('')

async function verificar(m) {
  const card = document.querySelector(`#m-${m.id}`)
  const controle = new AbortController()
  const timer = setTimeout(() => controle.abort(), TIMEOUT_MS)
  const inicio = performance.now()
  let status = 'fora'
  let detalhe = 'sem resposta'
  try {
    const r = await fetch(`/${m.id}/healthz`, { cache: 'no-store', signal: controle.signal })
    const ms = Math.round(performance.now() - inicio)
    if (r.ok) {
      status = 'online'
      detalhe = `${ms} ms`
      // o template devolve { status, modulo, pod, banco }
      const tipo = r.headers.get('Content-Type') || ''
      if (tipo.includes('json')) {
        const dados = await r.json().catch(() => null)
        if (dados?.banco && dados.banco !== 'ok') {
          status = 'alerta'
          detalhe = 'no ar, banco indisponível'
        } else if (dados?.pod) {
          detalhe = `${ms} ms · pod ${String(dados.pod).slice(-5)}`
        }
      }
    } else {
      // 404 = ainda não publicado (Traefik sem rota); 5xx = publicado com erro
      detalhe = r.status === 404 ? 'ainda não publicado' : `HTTP ${r.status}`
    }
  } catch {
    detalhe = controle.signal.aborted ? 'tempo esgotado' : 'sem resposta'
  } finally {
    clearTimeout(timer)
  }

  card.dataset.status = status
  card.querySelector('.status-texto').textContent =
    { online: 'no ar', alerta: 'atenção', fora: 'fora do ar' }[status]
  card.querySelector('.detalhe').textContent = detalhe
  return status
}

async function atualizar() {
  const resultados = await Promise.all(MODULOS.map(verificar))
  document.querySelector('#online').textContent = `${resultados.filter((s) => s !== 'fora').length}/4`
  document.querySelector('#atualizado').textContent =
    `atualizado às ${new Date().toLocaleTimeString('pt-BR')} · a cada ${INTERVALO_MS / 1000}s`
}

atualizar()
setInterval(() => {
  if (!document.hidden) atualizar()
}, INTERVALO_MS)
