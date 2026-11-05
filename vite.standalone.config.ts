import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vite';
import solid from 'vite-plugin-solid';

/**
 * Standalone build: everything (Solid included) is bundled into a single IIFE.
 * Drop `dialer.js` on any page and use `<mycarsafe-dialer>` immediately.
 */
export default defineConfig({
  plugins: [solid()],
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
