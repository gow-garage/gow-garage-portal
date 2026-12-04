import 'gow-garage-ui'
import './portal.css'
import { MODULOS, ICONES, svg, escapar } from './modulos.js'

// /<modulo>/... -> qual módulo a pessoa tentou abrir
const id = (location.pathname.split('/')[1] || '').toLowerCase()
const m = MODULOS.find((x) => x.id === id)
const nome = m?.nome ?? (id ? id.charAt(0).toUpperCase() + id.slice(1) : 'Novo módulo')

document.title = `${nome} — em desenvolvimento · Gow Garage`
document.querySelector('#nome').textContent = nome
if (ICONES[id]) document.querySelector('#icone').innerHTML = svg(id, 30)
else document.querySelector('#icone').remove()
if (m?.desc) {
  const oque = document.querySelector('#oque')
  oque.innerHTML = `<strong>O que vai ter aqui:</strong> ${escapar(m.desc)}`
  oque.hidden = false
}

const shell = document.querySelector('gow-garage-shell')
shell.setAttribute('modulo', id)
shell.setAttribute('titulo', nome)
