import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// REQUEST_LAYER=finished builds this same first port on top of the request layer of the finished version
// (after/src/request.ts). The difference between the two builds is what that one file is worth.
const finished = process.env.REQUEST_LAYER === 'finished';

export default defineConfig({
  base: './',
  plugins: [react()],
  resolve: {
    alias: finished ? [{ find: /^\.\/request$/, replacement: fileURLToPath(new URL('../after/src/request.ts', import.meta.url)) }] : [],
    dedupe: ['react', 'react-dom'],
  },
  server: { fs: { allow: ['..'] } },
});
