# DanStore Web

## Project Info
This is the web frontend for DanStore, a Microsoft Store Explorer.

## How to run locally

```sh
# Step 1: Install dependencies
npm i

# Step 2: Start the development server
npm run dev
```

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

- Entry points are unified across the header donate button, the footer "Support this project" link, and the direct `/donate` / `/donation` routes.
- `GET /api/donate` supplies the Ko-fi handle, embed URL, currency, goal and milestones.
- `GET /api/donate/supporters?since=<ISO>` supplies verified totals, goal progress and the public supporter wall. The page polls it every 10 s while a visitor is paying; when Ko-fi's webhook confirms a payment made after the page opened, the page thanks the visitor by name (if they chose to be public).
- The visitor pays on Ko-fi, either in the embedded panel (`frame-src https://ko-fi.com` in `vercel.json`) or in a new tab.
- `VITE_KOFI_USERNAME` (optional) lets the page still link to Ko-fi if the backend is unreachable. The backend's `DANSTORE_KOFI_USERNAME` is the source of truth.

## Route refresh strategy

- Vercel SPA fallback is handled in `vercel.json` rewrites.
- Additional static-host fallback is provided via `public/_redirects` (`/* /index.html 200`) for Netlify-style hosts.
