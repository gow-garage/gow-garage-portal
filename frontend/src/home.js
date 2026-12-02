import { usuario } from 'gow-garage-ui'
import './portal.css'
import { iniciarAssistente } from './assistente.js'

// Home do produto (entregável do cliente): atalhos e módulos.
// Saúde dos módulos NÃO aparece aqui — isso é acompanhado no Grafana.

const ICONES = {
  pecas: '<circle cx="12" cy="12" r="3"/><path d="M12 2.5v3M12 18.5v3M2.5 12h3M18.5 12h3M5.3 5.3l2.1 2.1M16.6 16.6l2.1 2.1M5.3 18.7l2.1-2.1M16.6 7.4l2.1-2.1"/>',
  servicos: '<path d="M14.5 6.5a4 4 0 0 0-5.2 5.2L3.5 17.5l3 3 5.8-5.8a4 4 0 0 0 5.2-5.2l-2.6 2.6-2.4-.6-.6-2.4z"/>',
  orcamentos: '<path d="M7 3h7l4 4v14H7z"/><path d="M14 3v4h4"/><path d="M9.5 12h6M9.5 15.5h6M9.5 8.5h2"/>',
  financeiro: '<rect x="3" y="6" width="18" height="12" rx="2"/><circle cx="12" cy="12" r="2.5"/><path d="M6.5 9.5v5M17.5 9.5v5"/>',
}

const ATALHOS = [
  { modulo: 'orcamentos', titulo: 'Novo orçamento', desc: 'Cliente chegou? Abra o orçamento pela placa.' },
  { modulo: 'pecas', titulo: 'Buscar peça', desc: 'Preço e estoque por veículo.' },
  { modulo: 'servicos', titulo: 'Tabela de serviços', desc: 'Mão de obra, tempo e valor.' },
  { modulo: 'financeiro', titulo: 'Receber pagamento', desc: 'Dê baixa em pix, cartão ou dinheiro.' },
]

const MODULOS = [
  {
    id: 'orcamentos',
    nome: 'Orçamentos e OS',
    desc: 'Cliente, veículo, peças e serviços em um orçamento que, aprovado, vira ordem de serviço.',
  },
  {
    id: 'pecas',
    nome: 'Peças',
    desc: 'Estoque da oficina: preço de custo e venda, compatibilidade por veículo e alerta de estoque baixo.',
  },
  {
    id: 'servicos',
    nome: 'Serviços',
    desc: 'Catálogo de mão de obra por categoria — motor, freios, suspensão, elétrica — com tempo e valor.',
  },
  {
    id: 'financeiro',
    nome: 'Financeiro',
    desc: 'Contas a receber: lançamentos, baixa de pagamento e o resumo do mês.',
  },
]

const svg = (id, tam) =>
  `<svg viewBox="0 0 24 24" width="${tam}" height="${tam}" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICONES[id]}</svg>`

const escapar = (s) =>
  String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])

// Saudação e data
const agora = new Date()
const hora = agora.getHours()
const saudacao = hora < 12 ? 'Bom dia' : hora < 18 ? 'Boa tarde' : 'Boa noite'
const u = usuario()
const primeiroNome = u?.nome ? u.nome.split(/\s+/)[0] : ''
document.querySelector('#saudacao').textContent = primeiroNome ? `${saudacao}, ${primeiroNome}!` : `${saudacao}!`
const data = agora.toLocaleDateString('pt-BR', { weekday: 'long', day: 'numeric', month: 'long' })
document.querySelector('#data').textContent = data.charAt(0).toUpperCase() + data.slice(1)

document.querySelector('#atalhos').innerHTML = ATALHOS.map(
  (a) => `
  <a class="atalho" href="/${a.modulo}/">
    <span class="atalho-icone">${svg(a.modulo, 22)}</span>
    <span class="atalho-texto"><strong>${escapar(a.titulo)}</strong><small>${escapar(a.desc)}</small></span>
  </a>`
).join('')

document.querySelector('#modulos').innerHTML = MODULOS.map(
  (m) => `
  <article class="modulo">
    <span class="modulo-icone">${svg(m.id, 26)}</span>
    <h3>${escapar(m.nome)}</h3>
    <p class="modulo-desc">${escapar(m.desc)}</p>
    <div class="modulo-rodape">
      <a class="gg-btn gg-btn-pequeno" href="/${m.id}/">Abrir</a>
    </div>
  </article>`
).join('')

iniciarAssistente()
