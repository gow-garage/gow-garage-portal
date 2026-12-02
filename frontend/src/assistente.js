// Chat do assistente de IA na home (EM TESTE: só aparece para o perfil admin).
// Fala com POST /api/assistente/chat e lê a resposta em streaming (NDJSON).
import { token, usuario } from 'gow-garage-ui'

const SUGESTOES = [
  'Quais peças estão com estoque baixo?',
  'Que peças de freio servem num Gol 2015?',
  'Quanto custa uma troca de óleo e quanto tempo leva?',
  'Como faço para abrir um orçamento?',
]

const NOMES_FERRAMENTA = {
  listar_modulos: 'Vendo os módulos',
  listar_tabelas: 'Lendo a estrutura do banco',
  consultar: 'Consultando o banco',
}

const escapar = (s) =>
  String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])

// Markdown mínimo e seguro (escapa tudo antes): negrito, código, listas e tabelas
function markdown(texto) {
  const linhas = escapar(texto).split('\n')
  const html = []
  let lista = false
  let tabela = null
  const inline = (s) => s.replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>').replace(/`([^`]+)`/g, '<code>$1</code>')
  const fecharLista = () => { if (lista) { html.push('</ul>'); lista = false } }
  const fecharTabela = () => {
    if (!tabela) return
    const [cab, ...corpo] = tabela.filter((l) => !/^\s*\|?\s*:?-{2,}/.test(l))
    const cel = (l) => l.trim().replace(/^\||\|$/g, '').split('|').map((c) => inline(c.trim()))
    html.push('<div class="chat-tabela"><table><thead><tr>' + cel(cab).map((c) => `<th>${c}</th>`).join('') +
      '</tr></thead><tbody>' + corpo.map((l) => '<tr>' + cel(l).map((c) => `<td>${c}</td>`).join('') + '</tr>').join('') +
      '</tbody></table></div>')
    tabela = null
  }
  for (const l of linhas) {
    if (/^\s*\|.*\|\s*$/.test(l)) { fecharLista(); (tabela ??= []).push(l); continue }
    fecharTabela()
    const item = l.match(/^\s*(?:[-*]|\d+\.)\s+(.*)/)
    if (item) { if (!lista) { html.push('<ul>'); lista = true } html.push(`<li>${inline(item[1])}</li>`); continue }
    fecharLista()
    const titulo = l.match(/^#{1,4}\s+(.*)/)
    if (titulo) html.push(`<p><strong>${inline(titulo[1])}</strong></p>`)
    else if (l.trim()) html.push(`<p>${inline(l)}</p>`)
  }
  fecharLista(); fecharTabela()
  return html.join('')
}

export function iniciarAssistente() {
  const u = usuario()
  const secao = document.querySelector('#assistente')
  if (!secao || u?.role !== 'admin') return
  secao.hidden = false

  const historico = []
  const lista = secao.querySelector('.chat-mensagens')
  const form = secao.querySelector('form')
  const campo = form.querySelector('textarea')
  const botao = form.querySelector('button')
  const status = secao.querySelector('.chat-status')
  const sugestoes = secao.querySelector('.chat-sugestoes')

  sugestoes.innerHTML = SUGESTOES.map((s) => `<button type="button" class="chat-sugestao">${escapar(s)}</button>`).join('')
  sugestoes.addEventListener('click', (e) => {
    if (e.target.matches('.chat-sugestao')) { campo.value = e.target.textContent; form.requestSubmit() }
  })

  fetch('/api/assistente/status', { headers: { Authorization: `Bearer ${token()}` } })
    .then((r) => (r.ok ? r.json() : null))
    .then((s) => {
      if (!s?.ok) status.textContent = 'Assistente indisponível no momento.'
      else if (!s.autenticado) status.textContent = 'Assistente instalado, aguardando credencial.'
      else status.textContent = s.modo === 'api-key' ? '' : 'Modo de teste'
    })
    .catch(() => { status.textContent = 'Assistente indisponível no momento.' })

  const adicionar = (papel, html) => {
    const el = document.createElement('div')
    el.className = `chat-msg chat-${papel}`
    el.innerHTML = html
    lista.append(el)
    lista.scrollTop = lista.scrollHeight
    return el
  }

  campo.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); form.requestSubmit() }
  })

  form.addEventListener('submit', async (e) => {
    e.preventDefault()
    const texto = campo.value.trim()
    if (!texto || botao.disabled) return
    campo.value = ''
    sugestoes.hidden = true
    botao.disabled = true
    historico.push({ papel: 'usuario', texto })
    adicionar('usuario', `<p>${escapar(texto)}</p>`)
    const resposta = adicionar('assistente', '<p class="chat-pensando">Pensando…</p>')
    const passos = document.createElement('div')
    passos.className = 'chat-passos'
    let acumulado = ''

    try {
      const r = await fetch('/api/assistente/chat', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token()}` },
        body: JSON.stringify({ mensagens: historico.slice(-20) }),
      })
      if (!r.ok) {
        const erro = await r.json().catch(() => null)
        throw new Error(erro?.erro ?? (r.status === 429 ? 'Muitas perguntas seguidas. Aguarde um minuto.' : `Erro ${r.status}`))
      }
      const leitor = r.body.getReader()
      const dec = new TextDecoder()
      let resto = ''
      for (;;) {
        const { done, value } = await leitor.read()
        if (done) break
        resto += dec.decode(value, { stream: true })
        const linhas = resto.split('\n')
        resto = linhas.pop()
        for (const linha of linhas) {
          if (!linha.trim()) continue
          const ev = JSON.parse(linha)
          if (ev.tipo === 'texto') {
            acumulado += ev.texto
            resposta.innerHTML = markdown(acumulado)
            if (passos.childElementCount) resposta.prepend(passos)
          } else if (ev.tipo === 'ferramenta') {
            const p = document.createElement('span')
            p.textContent = NOMES_FERRAMENTA[ev.nome] ?? ev.nome
            passos.append(p)
            if (!acumulado) { resposta.innerHTML = ''; resposta.append(passos) }
          } else if (ev.tipo === 'erro') {
            throw new Error(ev.mensagem)
          }
          lista.scrollTop = lista.scrollHeight
        }
      }
      if (!acumulado) throw new Error('O assistente não respondeu.')
      historico.push({ papel: 'assistente', texto: acumulado })
    } catch (erro) {
      historico.pop()
      resposta.classList.add('chat-erro')
      resposta.innerHTML = `<p>${escapar(erro.message)}</p>`
    } finally {
      botao.disabled = false
      campo.focus()
    }
  })
}
