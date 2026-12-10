import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  // npm run dev'de /api isteklerini yerel API'ye yönlendirir (hot reload); prod'da bu işi nginx yapar.
  server: { proxy: { '/api': 'http://localhost:5001' } },
  // SonarCloud için: lcov.info'daki yollar repo köküne göre yazılsın (frontend/src/...).
  // include: testi olmayan dosyalar da rapora girsin (yoksa coverage olduğundan iyi görünür).
  test: { coverage: { include: ['src/**'], reporter: ['text', ['lcovonly', { projectRoot: '..' }]] } },
})
