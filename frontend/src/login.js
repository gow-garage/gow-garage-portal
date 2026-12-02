import { api, salvarToken, usuario, ErroApi } from 'gow-garage-ui'
import './portal.css'

// Para onde voltar depois do login (?volta=). Só aceita o mesmo domínio.
function destino() {
  const volta = new URLSearchParams(location.search).get('volta')
  if (!volta) return '/'
  try {
    const url = new URL(volta, location.origin)
    if (url.origin !== location.origin || url.pathname.startsWith('/login')) return '/'
    return url.pathname + url.search + url.hash
  } catch {
    return '/'
  }
}

// Já logado? Segue direto.
if (usuario()) location.replace(destino())

const form = document.querySelector('#form')
const erro = document.querySelector('#erro')
const botao = document.querySelector('#entrar')
document.querySelector('#usuario').focus()

form.addEventListener('submit', async (e) => {
  e.preventDefault()
  erro.hidden = true
  const dados = Object.fromEntries(new FormData(form))
  if (!dados.usuario?.trim() || !dados.senha) {
    erro.textContent = 'Informe usuário e senha.'
    erro.hidden = false
    return
  }

  botao.disabled = true
  botao.textContent = 'Entrando...'
  try {
    const r = await api('api/auth/login', {
      method: 'POST',
      body: { usuario: dados.usuario.trim(), senha: dados.senha },
      semAuth: true,
    })
    salvarToken(r.token)
    location.replace(destino())
  } catch (ex) {
    erro.textContent =
      ex instanceof ErroApi ? ex.message : 'Não foi possível falar com o portal. Verifique a conexão.'
    erro.hidden = false
    document.querySelector('#senha').select()
  } finally {
    botao.disabled = false
    botao.textContent = 'Entrar'
  }
})
