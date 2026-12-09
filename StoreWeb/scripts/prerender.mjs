// Renders the site's static pages to HTML after `vite build`; see
// src/prerender.tsx for why. Writes dist/index.html (the home page),
// dist/<path>.html for each other page (served through vercel.json's
// rewrites), dist/404.html, which Vercel returns with a 404 status for any
// address nothing else matches, and dist/sitemap.xml. Every page starts from
// dist/app-shell.html, the built index.html with an empty #root
// (vite.config.ts), which stays as it is for the service worker and the app
// pages (api/app/[id].js).
import { build } from 'vite';
import react from '@vitejs/plugin-react-swc';
import { readFileSync } from 'node:fs';
import { mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { injectIntoTemplate } from '../api/_appPage.js';
import { inlineStylesheets } from '../src/lib/inlineStyles.js';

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
// The stylesheet goes into the shell itself, so every page (and the app
// pages api/app/[id].js builds from the shell) paints without a second
// request; the CSP allows inline styles, not inline scripts.
const template = inlineStylesheets(await readFile(join(dist, 'app-shell.html'), 'utf8'), (href) => readFileSync(join(dist, href), 'utf8'));
await writeFile(join(dist, 'app-shell.html'), template);

// #root names the address it was rendered for, so the browser hydrates the
// HTML only there (src/lib/hydration.ts).
const write = async (file, path, page) => {
  const html = injectIntoTemplate(template, page.head, page.body)?.replace('<div id="root">', `<div id="root" data-prerendered="${path}">`);
  if (!html) throw new Error('dist/app-shell.html is not the app template');
  await mkdir(dirname(file), { recursive: true });
  await writeFile(file, html);
};

await write(join(dist, 'index.html'), '/', render('/'));
for (const path of STATIC_PAGES) await write(join(dist, `${path}.html`), path, render(path));
await write(join(dist, '404.html'), NOT_FOUND_PATH, render(NOT_FOUND_PATH));
await writeFile(join(dist, 'sitemap.xml'), renderSitemap(new Date().toISOString().slice(0, 10)));
await rm(outDir, { recursive: true, force: true });
console.log(`Prerendered the home page, ${STATIC_PAGES.length} other pages and 404.html`);
// Timers the app starts while rendering (query caches) would keep Node running.
process.exit(0);
