# Screenshots of DanStore for Windows

Shown on <https://danstore.kavangi.co.ke/windows>. Each name below is a slot
on that page. A slot with no file shows a plain placeholder frame instead,
so the page never looks broken while screenshots are missing.

| File name | What it should show | Where it appears |
|---|---|---|
| `home-dark` | Home page in the dark theme | Top of the page, for visitors using dark mode |
| `home-light` | Home page in the light theme | Top of the page, for visitors using light mode |
| `app-page` | One app's page: icon, name, Install/Open button, screenshots, description | "Every app gets a proper page" |
| `downloads-progress` | The Downloads page with a download running (amount, speed, time left) | "Downloads you can follow" |
| `updates` | The Updates page with a few updates and the Update all button | "Updates for every Store app" |

## How to add or replace one

1. Capture the app window only (no desktop), at 100% zoom, in a 16:10-ish
   window. Today's files are 1280×820; keep the same size if you can, so
   nothing on the page changes shape.
2. Save it as `<name>.webp` (or `<name>.png`), and a 640 px wide copy as
   `<name>-640.webp` for phones. Keep each full-size file under about
   100 KB (WebP quality 80 is usually right).
3. List it in `StoreWeb/src/content/windowsScreenshots.ts` with its width
   and height (and `small: true` when the 640 px copy is there).
4. Run `npm run test:unit`: it checks every listed file exists at the listed
   size, and that no file here is left unlisted.

Use real screenshots of the released app only, never mock-ups.

The files here show the DanStore version named by `danStoreVersion` in
`StoreWeb/src/content/windowsComparison.ts`, the site's one app version
(the alt texts say it, from `SCREENSHOT_VERSION`). When that version is
raised, capture all of them again from the new version. They were
captured on Windows 11 from the app's own window (PrintWindow, so nothing
else on the screen gets in) and scaled from 1600×1025 to 1280×820.

Known problem: `downloads-progress` was captured from a build just before
the release, and shows Visual Studio Code at the Store listing's version
rather than the version its setup really installs, which the released app
shows. Capture it again from the released app.
