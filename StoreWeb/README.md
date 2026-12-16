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
npm run test:unit   # Vitest: packages, IDs, regions, app-page SEO and pre-rendering
npm test            # Playwright end-to-end, every browser, against `npm run dev`
CI=1 npm test       # As CI runs it: Chromium desktop + phone, against `vite preview` (build first)
```

API responses are stubbed in the specs. Tests tagged `@live` search the real
Store through the backend; CI skips them, so run them locally with
`npx playwright test --grep @live` and `VITE_DEV_PROXY_TARGET` pointing at an API.

On every pull request CI runs lint, type check, unit tests, the build and the
end-to-end tests (the Playwright report is uploaded when they fail).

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

## App pages for search engines

Every Store app has a page at `/product/<ProductID>` that search engines can
index without running JavaScript:

- `vercel.json` rewrites `/product/:id` to `api/app/[id].js`, which looks the
  app up through the backend and serves the app shell (`app-shell.html`, the
  built `index.html` with an empty `#root`) with the app's
  title, description, canonical URL, Open Graph tags and `SoftwareApplication`
  structured data in `<head>`, and a readable copy of the page in `#root`
  (HTML from `api/_appPage.js`). In a browser React replaces `#root` as usual
  and react-helmet takes over every tag marked `data-rh`.
- `src/lib/appSeo.js` builds the titles, descriptions and structured data for
  both the function and the React page, so the two always agree. The
  structured data carries no ratings: they belong to the Microsoft Store, and
  Google does not allow marking up ratings collected elsewhere.
- `/sitemap-apps.xml` (`api/sitemap-apps.js`) lists every app on the Store's
  charts (`GET /api/sitemap/apps`, refreshed twice a day); `robots.txt` points
  to it next to the static `sitemap.xml`.
- Unknown IDs answer 404 with `noindex`; lower-case IDs redirect to the
  upper-case canonical address; if the API is down the page answers 503 so
  crawlers come back later, and visitors still get the app.

## Store region

The globe button in the header picks the Microsoft Store market and language
(`src/lib/region.ts`, `RegionContext`). It starts from the browser's locale,
is remembered in `localStorage`, and is sent as `market`/`lang` on every API
request; query keys include it, so switching region refetches. Prices,
availability, search results and the charts on the home page follow it.

## Error tracking

Set `VITE_SENTRY_DSN` in the Vercel project (and optionally `VITE_ENVIRONMENT`)
to report browser errors to Sentry. The SDK is a separate chunk loaded after
start-up; without a DSN the build contains no Sentry code at all. Only errors
are sent: no tracing, no replay, no personal data. The API reports its own
errors when `SENTRY_DSN` is set on Render (see `../.env.example`).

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

## DanStore for Windows (`/windows`)

- The download page for the desktop app. Its download box fetches `/downloads/windows/latest.json` in the browser (`cache: 'no-store'`); CI copies the release files and that manifest into `public/downloads/windows/` before deploying. Nothing under `public/downloads/` is committed.
- Parsing, the x64/ARM64 choice and formatting live in `src/lib/windowsRelease.ts` (tested in `windowsRelease.test.ts`). Download links must be https on the site's own host, or a path on it.
- Until the manifest exists (and always in local dev) the box shows "Coming soon". The prerendered `dist/windows.html` shows a loading skeleton, never a version.
- "Also for Linux and macOS" (`#linux`, `#macos`) reads `/downloads/linux/latest.json` and `/downloads/macos/latest.json` the same way (`src/lib/unixRelease.ts`, `src/components/UnixDownload.tsx`). Only those manifests and their `.sig` are deployed with the site: the Linux and macOS files are on the repo's GitHub release `desktop-v<version>` (the deploy uploads them there), because all of them together are far over the 100 MB a Vercel CLI deploy may upload on the Hobby plan. Links must be on the site or under `https://github.com/Riskraptor/Danstore/releases/download/`.
- Screenshots are in `public/screenshots/windows/`. That folder's README lists the five expected names (`home-dark`, `home-light`, `app-page`, `downloads-progress`, `updates`) and how to add one. A file only shows once it is listed in `src/content/windowsScreenshots.ts`, with its size. Any listed name without a file shows a plain "Screenshot coming soon" frame drawn in CSS, never a fake picture of the app. `windowsScreenshots.test.ts` reads each image's header, and fails if the list and the folder disagree.
- The comparison with the Microsoft Store (the "In our side-by-side tests" cards and both tables) comes from one file: `src/content/windowsComparison.ts`. Its numbers are from the DanStore 1.0.0 audit (`../docs/chapter-2-audit.md`). Values to re-measure are marked `// 1.0.0`, and features to re-check are marked `// re-check`. After new measurements, update `danStoreVersion` and `measuredOn`, then set `awaitingNewMeasurements` to `false`; this removes the "results for 1.0.0" note. Keep the rows where the Microsoft Store does better. `windowsComparison.test.ts` fails if none are left.

## Look and feel

- The site follows the desktop app's Windows 11 style: the colours, corner radii and motion come from `../Desktop/src/DanStore.App/App.axaml` and `Styles/Controls.axaml` beside it. Theme colours are CSS variables in `src/index.css`, light and dark. In dark mode the accent is `#5EA4FF`, a touch lighter than the app's `#4C9AFF`, so links pass WCAG AA contrast on tinted surfaces.
- Text uses the system fonts: Segoe UI on Windows and each other platform's own UI font. No web fonts are downloaded. Windows 11 also has Segoe UI Variable, but we don't use it: every weight other than Regular is built on the fly, which added 50-100 ms of layout to each cold page load in our tests.
- Shared pieces: `.fluent-card` (a card with a hairline border, a shade darker along the bottom edge, the way Windows 11 shows elevation), `.lift` (a small rise and soft shadow on hover, for clickable cards) and `.acrylic` (the frosted header). Cards deliberately have no resting shadow: blurred shadows on thirty-odd cards cost about a second of drawing time in Lighthouse's phone test. Shadows are kept for hover, menus, dialogs and the screenshot frames. Fades and lifts take 140–200 ms, and all of them are turned off when the visitor asks for reduced motion.

## Route refresh strategy

- Vercel SPA fallback is handled in `vercel.json` rewrites.
- The home page, the tools, `/windows`, the guides and the legal pages are rendered to HTML at build time (`scripts/prerender.mjs`, from `src/prerender.tsx`). The home page goes into `index.html` itself, so the empty app shell is kept as `app-shell.html` (emitted by `vite.config.ts`): the service worker answers page visits with it, and the app pages are built from it.
- Every page carries the stylesheet in a `<style>` element instead of linking it (`src/lib/inlineStyles.js`, run by the prerender on `app-shell.html`, which the other pages and the app pages start from), so the first paint doesn't wait for a second request. The CSP allows inline styles (`style-src 'unsafe-inline'`); scripts stay files (`script-src 'self'`).
- In the browser React hydrates those pages (`src/main.tsx`): it keeps their HTML and attaches to it instead of drawing the page again. Each page's `#root` names the address it was rendered for (`data-prerendered`); any other address, or a query string such as `?q=`, gets a fresh render. Anything that depends on the visitor's browser (saved theme, region, recent searches, what was typed before a reload, the year) renders as it did at build time until hydration is over, then switches (`src/lib/hydration.ts`). `tests/hydration.spec.ts` loads every prerendered page in light and dark, on a desktop and a phone, and fails on any hydration error or if React redraws the page.
- Pieces nobody needs at load wait until they are used: the toaster (sonner) arrives with the first notice (`src/lib/notify.ts` queues it), the package results table with the first lookup, the command palette on first open. `vite.config.ts` keeps their libraries out of the `vendor` chunk every page loads. API calls use `fetch` (`src/services/api.ts`), not axios.
- Additional static-host fallback is provided via `public/_redirects` (`/* /app-shell.html 200`) for Netlify-style hosts.
