#!/usr/bin/env node
// Writes public/catalog/apps.json for DanStore: reads catalog/apps.source.json,
// asks GitHub for each app's newest release (with its files' SHA-256), and
// takes DanStore's own files from public/downloads/<system>/latest.json
// (Windows', and Linux's and macOS's when the deploy put them there).
// The release job then signs apps.json with the release key.
//
// Usage: node scripts/build-catalog.mjs   (from StoreWeb; GITHUB_TOKEN optional)

import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildCatalog, buildPicks, checkUrl, flathubIcon } from './catalog-lib.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const source = JSON.parse(await readFile(join(root, 'catalog', 'apps.source.json'), 'utf8'));
const picksSource = JSON.parse(await readFile(join(root, 'catalog', 'picks.source.json'), 'utf8'));

/** A system's latest.json from public/downloads, or null when this deploy has none. */
async function readLatest(system, required) {
  try {
    return JSON.parse((await readFile(join(root, 'public', 'downloads', system, 'latest.json'), 'utf8')).replace(/^\uFEFF/, ''));
  } catch (error) {
    if (required || error.code !== 'ENOENT') throw error;
    return null;
  }
}
const latest = { windows: await readLatest('windows', true), linux: await readLatest('linux', false), macos: await readLatest('macos', false) };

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

// Every picked package is checked where its source keeps it (winget-pkgs,
// formulae.brew.sh, flathub.org); one that isn't there, or can't be checked
// now, is left out. Flathub's answer also gives the app's icon.
async function check(ref) {
  const url = checkUrl(ref);
  if (!url) return { found: false };
  const headers = { 'User-Agent': 'danstore-catalog', Accept: 'application/json' };
  if (url.startsWith('https://api.github.com/') && process.env.GITHUB_TOKEN) headers.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`;
  for (let attempt = 1; attempt <= 3; attempt++) {
    try {
      const response = await fetch(url, { headers, signal: AbortSignal.timeout(30000) });
      if (response.status === 404) return { found: false };
      if (response.ok) return { found: true, body: ref.startsWith('flatpak:') ? await response.json() : null };
    } catch {
      // Tried again below.
    }
    await new Promise((resolve) => setTimeout(resolve, 2000 * attempt));
  }
  warnings.push(`couldn't check ${ref} just now`);
  return { found: false };
}

const refs = [...new Set(picksSource.picks.flatMap((p) => p.packages.map((x) => x.ref)))];
const checked = new Map();
for (let i = 0; i < refs.length; i += 6) {
  const batch = refs.slice(i, i + 6);
  const answers = await Promise.all(batch.map(check));
  batch.forEach((ref, n) => checked.set(ref, answers[n]));
}
const found = new Set([...checked].filter(([, a]) => a.found).map(([ref]) => ref));
const icons = {};
for (const pick of picksSource.picks) {
  const flathub = pick.packages.find((p) => p.ref.startsWith('flatpak:') && checked.get(p.ref)?.found);
  const icon = flathub ? flathubIcon(checked.get(flathub.ref).body) : undefined;
  if (icon) icons[pick.id] = icon;
}
const picked = buildPicks(picksSource, found, icons);
warnings.push(...picked.warnings);
catalogue.picks = picked.picks;
console.log(`Picks: ${picked.picks.length} of ${picksSource.picks.length} apps, ${found.size} of ${refs.length} packages found, ${Object.keys(icons).length} icons from Flathub.`);

for (const warning of warnings) console.log(`::warning::Catalogue: ${warning}`);
const out = join(root, 'public', 'catalog', 'apps.json');
await mkdir(dirname(out), { recursive: true });
await writeFile(out, JSON.stringify(catalogue, null, 2) + '\n');
for (const app of catalogue.apps) console.log(`${app.name} ${app.version}: ${app.installers.map((i) => `${i.os}/${i.arch}/${i.type}`).join(', ')}`);
