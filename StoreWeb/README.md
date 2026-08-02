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

## Donation Flow

- Entry points are unified across header donate button, footer "Support This Project", and direct `/donate`/`/donation` routes.
- Flow steps: **amount → wallet → confirm → status**.
- Wallet/config is loaded from `GET /api/donate` with graceful fallback support.
- "I have sent the donation" records a tracking event via `POST /api/donate/track`.

### Optional Etherscan integration

Set these Vite env vars to enable transaction verification UX:

- `VITE_ETHERSCAN_BASE_URL` (default `https://etherscan.io`)
- `VITE_ETHERSCAN_API_URL` (default `https://api.etherscan.io/api`)
- `VITE_ETHERSCAN_API_KEY` (optional; required for verification polling/button)

## Route refresh strategy

- Vercel SPA fallback is handled in `vercel.json` rewrites.
- Additional static-host fallback is provided via `public/_redirects` (`/* /index.html 200`) for Netlify-style hosts.
