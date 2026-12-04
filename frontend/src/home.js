import { usuario } from 'gow-garage-ui'
import './portal.css'
import { iniciarAssistente } from './assistente.js'
import { ATALHOS, MODULOS, svg, escapar } from './modulos.js'

// Home do produto (entregável do cliente): atalhos e módulos.
// Saúde dos módulos NÃO aparece aqui — isso é acompanhado no Grafana.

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
