import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  // npm run dev'de /api isteklerini yerel API'ye yönlendirir (hot reload); prod'da bu işi nginx yapar.
  server: { proxy: { '/api': 'http://localhost:5001' } },
})
