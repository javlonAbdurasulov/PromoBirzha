/// <reference types="vitest/config" />
import { fileURLToPath, URL } from 'node:url';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// Фронт и API работают с одного адреса (same-origin): в разработке это обеспечивает прокси Vite,
// в проде — обратный прокси. Поэтому CORS не нужен, а refresh-cookie с SameSite=Strict работает.
const apiTarget = process.env.API_PROXY_TARGET ?? 'http://localhost:5080';

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': { target: apiTarget, changeOrigin: false },
      '/health': { target: apiTarget, changeOrigin: false },
      // Живые обновления заказов (SignalR): WebSocket через тот же адрес.
      '/hubs': { target: apiTarget, changeOrigin: false, ws: true },
    },
  },
  build: {
    // Исходники не публикуются: source maps уйдут в Sentry в фазе 7, но не на сайт.
    sourcemap: false,
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    // С ожиданием до 5 с (src/test/setup.ts) тесту целиком нужен запас больше стандартных 5 с.
    testTimeout: 20_000,
  },
});
