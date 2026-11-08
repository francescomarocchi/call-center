import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

/**
 * Standalone build: everything (React included) is bundled into a single IIFE.
 * Drop `dialer.js` on any page and use `<mycarsafe-dialer>` immediately.
 */
export default defineConfig({
  plugins: [react()],
  // Library builds do not get Vite's usual NODE_ENV replacement, and the
  // standalone bundle must not ship React's development build.
  define: {
    'process.env.NODE_ENV': JSON.stringify('production'),
  },
  build: {
    lib: {
      entry: fileURLToPath(new URL('./src/standalone.ts', import.meta.url)),
      formats: ['iife'],
      name: 'MyCarSafeDialer',
      fileName: () => 'dialer.js',
    },
    sourcemap: true,
    minify: true,
    emptyOutDir: false,
  },
});
