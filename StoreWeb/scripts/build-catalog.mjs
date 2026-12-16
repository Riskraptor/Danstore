#!/usr/bin/env node
// Writes public/catalog/apps.json for DanStore: reads catalog/apps.source.json,
// asks GitHub for each app's newest release (with its files' SHA-256), and
// takes DanStore's own files from public/downloads/windows/latest.json.
// The release job then signs apps.json with the release key.
//
// Usage: node scripts/build-catalog.mjs   (from StoreWeb; GITHUB_TOKEN optional)

import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildCatalog } from './catalog-lib.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const source = JSON.parse(await readFile(join(root, 'catalog', 'apps.source.json'), 'utf8'));
const latest = JSON.parse((await readFile(join(root, 'public', 'downloads', 'windows', 'latest.json'), 'utf8')).replace(/^﻿/, ''));

async function latestRelease(repo) {
  const headers = { Accept: 'application/vnd.github+json', 'User-Agent': 'danstore-catalog' };
  if (process.env.GITHUB_TOKEN) headers.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`;
  // A dropped connection and a refused request both get two more tries.
  for (let attempt = 1; ; attempt++) {
    let problem;
    try {
      const response = await fetch(`https://api.github.com/repos/${repo}/releases/latest`, { headers, signal: AbortSignal.timeout(30000) });
      if (response.ok) return response.json();
      problem = `GitHub answered ${response.status}`;
    } catch (error) {
      problem = `GitHub couldn't be reached (${error.cause?.code ?? error.message})`;
    }
    if (attempt >= 3) throw new Error(`${problem} for ${repo}'s latest release`);
    await new Promise((resolve) => setTimeout(resolve, 3000 * attempt));
  }
}

const repos = [...new Set(source.apps.map((a) => a.github).filter(Boolean))];
const releases = Object.fromEntries(await Promise.all(repos.map(async (repo) => [repo, await latestRelease(repo)])));
const { catalogue, warnings } = buildCatalog(source, releases, latest);

for (const warning of warnings) console.log(`::warning::Catalogue: ${warning}`);
const out = join(root, 'public', 'catalog', 'apps.json');
await mkdir(dirname(out), { recursive: true });
await writeFile(out, JSON.stringify(catalogue, null, 2) + '\n');
for (const app of catalogue.apps) console.log(`${app.name} ${app.version}: ${app.installers.map((i) => `${i.os}/${i.arch}/${i.type}`).join(', ')}`);
