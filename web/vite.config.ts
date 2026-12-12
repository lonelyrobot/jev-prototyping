import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [react()],
  server: {
    // Same origin for the browser, so the API needs no CORS and the session cookie just works.
    // changeOrigin: false keeps the browser's Host header, so Google's redirect URI is this
    // server's (e.g. http://localhost:5173/signin-oidc), not the API's. Vite turns changeOrigin on
    // when a target is given as a plain string.
    proxy: Object.fromEntries(
      ['/category', '/auth', '/signin-oidc'].map((path) => [
        path,
        { target: process.env.COLOR_API_URL ?? 'http://localhost:5000', changeOrigin: false },
      ]),
    ),
  },
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.tsx'], // e2e/ belongs to Playwright
  },
})
