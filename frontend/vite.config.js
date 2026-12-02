// Front do portal: duas páginas — "/" (home, dentro do shell) e "/login".
// No cluster o .NET serve o build (wwwroot); em dev, "npm run dev" com proxy
// para a API local (dotnet run em src/Api, porta 8080).
import { resolve } from 'node:path'
import { defineConfig } from 'vite'

const API = process.env.API_URL || 'http://localhost:8080'

export default defineConfig({
  base: '/',
  build: {
    rollupOptions: {
      input: {
        index: resolve(__dirname, 'index.html'),
        login: resolve(__dirname, 'login.html'),
      },
    },
  },
  server: {
    proxy: {
      '/api': API,
      '/.well-known': API,
      '/healthz': API,
    },
  },
})
