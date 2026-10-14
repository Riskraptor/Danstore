# DanStore Web

The web frontend for DanStore: search Windows apps, look up package details and convert Microsoft Store identifiers. Deployed on Vercel; the API lives in `../StoreAPI` and is deployed on Render.

## How to run locally

```sh
# Step 1: Install dependencies
npm i

# Step 2: Start the development server
npm run dev
```

## Tests

```sh
npm run test:unit   # Vitest: package grouping, PC recommendations, script generation, ID parsing
npm test            # Playwright end-to-end (API responses are stubbed in most specs)
```

CI runs lint, type check, unit tests and the build on every pull request.

## What the package explorer does

- **Every file Microsoft publishes** for an app, split into the app and its
  dependencies, with older versions hidden until asked for.
- **For your PC**: detects the visitor's processor (or lets them pick one) and
  selects the exact files that install the app there.
- **Download script**: a PowerShell script that saves each file under its real
  name (browsers save them under a GUID), verifies its SHA-1/SHA-256 against
  Microsoft's published digest, and can install them in the right order.
- **Link expiry**: Microsoft's signed links last about 15-20 minutes; the page
  counts down and fetches fresh ones on request.
- **Win32 Store apps** (XP... IDs such as VS Code) list the publisher's
  installers mirrored on Microsoft's CDN, with SHA-256 checksums.

## Technologies

- Vite
- TypeScript
- React
- shadcn-ui
- Tailwind CSS

## Donations (Ko-fi)

Support goes through [Ko-fi](https://ko-fi.com). The site never handles money
itself; the full setup (Ko-fi account, webhook, env vars) is in
[`../KOFI_SETUP.md`](../KOFI_SETUP.md).

- The header donate button and the footer "Support this project" link open the support popup (`DonationDialog` → `DonationPanel`); `/donate` and `/donation` render the same panel as a page for direct links and search.
- `GET /api/donate` supplies the Ko-fi handle, embed URL, currency, goal and milestones.
- `GET /api/donate/supporters?since=<ISO>` supplies totals, goal progress and the public supporter list. Once the checkout has loaded the panel polls it every 10 s; when Ko-fi's webhook confirms a payment made after that moment, the panel shows a thank-you in place (by name if the supporter chose to be public).
- The visitor pays inside the popup: Ko-fi's checkout is embedded (`frame-src https://ko-fi.com` in `vercel.json`), with a small "checkout not loading?" link to ko-fi.com as the only fallback.
- `VITE_KOFI_USERNAME` (optional) lets the page still link to Ko-fi if the backend is unreachable. The backend's `DANSTORE_KOFI_USERNAME` is the source of truth.

## Route refresh strategy

- Vercel SPA fallback is handled in `vercel.json` rewrites.
- Additional static-host fallback is provided via `public/_redirects` (`/* /index.html 200`) for Netlify-style hosts.
