import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import { readFileSync, writeFileSync, readdirSync } from 'node:fs';
import { createHash } from 'node:crypto';
const outDir = '../src/Hegu.MES.Api/wwwroot';
export default defineConfig({
  plugins: [
    vue(),
    {
      name: 'mes-offline-shell',
      closeBundle() {
        const worker = readFileSync('public/sw.js', 'utf8');
        const paths = ['/', '/logo.svg', '/manifest.webmanifest',
          ...readdirSync(outDir + '/assets').sort().map(file => '/assets/' + file)];
        const manifest = JSON.stringify(Object.fromEntries(paths.map(path => {
          const bytes = readFileSync(outDir + (path === '/' ? '/index.html' : path));
          return [path, 'sha256-' + createHash('sha256').update(bytes).digest('base64')];
        })));
        const hash = createHash('sha256').update(worker).update(manifest).digest('hex').slice(0,12);
        writeFileSync(outDir + '/sw.js', worker
          .replace('hegu-shell-dev', 'hegu-shell-' + hash)
          .replace('/* shell-manifest */ {}', manifest));
      },
    },
  ],
  build: {
    outDir,
    emptyOutDir: true,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes('/node_modules/@microsoft/signalr/'))
            return 'live-updates';
          if (/\/node_modules\/(vue|@vue)\//.test(id)) return 'vue-runtime';
        },
      },
    },
  },
  server: {
    proxy: {
      '/api': 'http://127.0.0.1:5280',
      '/updates': { target: 'http://127.0.0.1:5280', ws: true },
    },
  },
});
