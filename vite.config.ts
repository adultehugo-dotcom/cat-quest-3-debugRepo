import fs from 'node:fs';
import path from 'node:path';
import type { Plugin } from 'vite';
import { defineConfig } from 'vitest/config';

function readExternalGlbFiles(rootDir: string): string[] {
  const dir = path.resolve(rootDir, 'public/assets/models/external');
  if (!fs.existsSync(dir)) return [];
  try {
    return fs
      .readdirSync(dir)
      .filter((name) => name.toLowerCase().endsWith('.glb'))
      .sort();
  } catch {
    return [];
  }
}

function externalModelsManifestPlugin(): Plugin {
  let rootDir = process.cwd();
  return {
    name: 'external-models-manifest',
    configResolved(config) {
      rootDir = config.root;
    },
    configureServer(server) {
      server.middlewares.use((req, res, next) => {
        const cleanUrl = (req.url ?? '').split('?')[0];
        if (cleanUrl === '/assets/models/external-manifest.json') {
          const files = readExternalGlbFiles(rootDir);
          res.statusCode = 200;
          res.setHeader('Content-Type', 'application/json; charset=utf-8');
          res.setHeader('Cache-Control', 'no-cache');
          res.end(JSON.stringify({ files }));
          return;
        }
        next();
      });
    },
    generateBundle() {
      const files = readExternalGlbFiles(rootDir);
      this.emitFile({
        type: 'asset',
        fileName: 'assets/models/external-manifest.json',
        source: JSON.stringify({ files }, null, 2),
      });
    },
  };
}

export default defineConfig({
  base: './',
  plugins: [externalModelsManifestPlugin()],
  server: {
    port: 3000,
    host: '0.0.0.0',
    open: false,
    hmr: process.env.DISABLE_HMR !== 'true',
    watch: process.env.DISABLE_HMR === 'true' ? null : {},
  },
  build: {
    target: 'es2022',
    sourcemap: true,
  },
  test: {
    environment: 'node',
    include: ['tests/**/*.test.ts'],
  },
});
