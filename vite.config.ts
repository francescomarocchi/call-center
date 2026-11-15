import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

const apiTarget = process.env.VITE_API_PROXY_TARGET ?? 'http://localhost:8080';
const authTarget = process.env.VITE_AUTH_API_URL;

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: apiTarget, changeOrigin: true },
      '/health': { target: apiTarget, changeOrigin: true },
      '/ws': { target: apiTarget.replace(/^http/, 'ws'), ws: true },
      ...(authTarget
        ? {
            '/auth-api': {
              target: authTarget,
              changeOrigin: true,
              secure: false,
              cookieDomainRewrite: 'localhost',
              rewrite: (path: string) => path.replace(/^\/auth-api/, '/api/auth'),
            },
          }
        : {}),
    },
  },
  build: {
    sourcemap: true,
  },
});
