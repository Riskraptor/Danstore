# DanStore Web

The web frontend for DanStore: search Windows apps, look up package details and convert Microsoft Store identifiers. Deployed on Vercel; the API lives in `../StoreAPI` and is deployed on Render.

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

- The header donate button and the footer "Support this project" link open the support popup (`DonationDialog` → `DonationPanel`); `/donate` and `/donation` render the same panel as a page for direct links and search.
- `GET /api/donate` supplies the Ko-fi handle, embed URL, currency, goal and milestones.
- `GET /api/donate/supporters?since=<ISO>` supplies totals, goal progress and the public supporter list. Once the checkout has loaded the panel polls it every 10 s; when Ko-fi's webhook confirms a payment made after that moment, the panel shows a thank-you in place (by name if the supporter chose to be public).
- The visitor pays inside the popup: Ko-fi's checkout is embedded (`frame-src https://ko-fi.com` in `vercel.json`), with a small "checkout not loading?" link to ko-fi.com as the only fallback.
- `VITE_KOFI_USERNAME` (optional) lets the page still link to Ko-fi if the backend is unreachable. The backend's `DANSTORE_KOFI_USERNAME` is the source of truth.

## Route refresh strategy

- Vercel SPA fallback is handled in `vercel.json` rewrites.
- Additional static-host fallback is provided via `public/_redirects` (`/* /index.html 200`) for Netlify-style hosts.
