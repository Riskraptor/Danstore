// Renders the site's static pages to HTML after `vite build`; see
// src/prerender.tsx for why. Writes dist/<path>.html for each page (served
// through vercel.json's rewrites), dist/404.html, which Vercel returns with
// a 404 status for any address nothing else matches, and dist/sitemap.xml.
import { build } from 'vite';
import react from '@vitejs/plugin-react-swc';
import { mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { injectIntoTemplate } from '../api/_appPage.js';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const dist = join(root, 'dist');
const outDir = join(root, 'node_modules', '.prerender');

await build({
  configFile: false,
  root,
  logLevel: 'warn',
  plugins: [react()],
  resolve: { alias: { '@': join(root, 'src') } },
  // One self-contained file: some dependencies are CommonJS without
  // named exports Node can import.
  ssr: { noExternal: true },
  build: { ssr: 'src/prerender.tsx', outDir, emptyOutDir: true, copyPublicDir: false },
});

const { render, renderSitemap, STATIC_PAGES, NOT_FOUND_PATH } = await import(pathToFileURL(join(outDir, 'prerender.js')).href);
const template = await readFile(join(dist, 'index.html'), 'utf8');

const write = async (file, page) => {
  const html = injectIntoTemplate(template, page.head, page.body);
  if (!html) throw new Error('dist/index.html is not the app template');
  await mkdir(dirname(file), { recursive: true });
  await writeFile(file, html);
};

for (const path of STATIC_PAGES) await write(join(dist, `${path}.html`), render(path));
await write(join(dist, '404.html'), render(NOT_FOUND_PATH));
await writeFile(join(dist, 'sitemap.xml'), renderSitemap(new Date().toISOString().slice(0, 10)));
await rm(outDir, { recursive: true, force: true });
console.log(`Prerendered ${STATIC_PAGES.length} pages and 404.html`);
// Timers the app starts while rendering (query caches) would keep Node running.
process.exit(0);
