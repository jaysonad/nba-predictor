import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The .NET API runs on 127.0.0.1:5080; Vite proxies /api so the browser sees one origin (no CORS needed).
export default defineConfig({
  plugins: [react()],
  server: {
    host: '127.0.0.1',
    port: 5173,
    proxy: { '/api': { target: 'http://127.0.0.1:5080', changeOrigin: true } },
  },
})
