# Chapter 2 audit: DanStore 1.0.0 against the Microsoft Store

Measured on 9 December 2026 on the project PC: Windows 11 build 26300, x64, a
1920×1200 screen at 125% scaling, and a home connection that peaked at about
3.5 MB/s. Another program was downloading in the background throughout, so
both stores shared the line the same way. DanStore 1.0.0 was the installed
release copy. The Microsoft Store was the version this PC has today.

## How the numbers were taken

Most measurements came from a small timing tool written for this audit
(`vtimer`, kept outside the repo). It:

- launches or acts on a window;
- captures that window about 10 times a second, even when other windows cover it;
- polls UI Automation to see when the search box can be used, and when a status
  text such as "12 MB of 80 MB" or an "Open" button appears;
- compares frames, so we know when the screen stopped changing.

Each time below is from the click or key press (t = 0) to the moment named.
Where a store was run twice, both runs are shown.

"Before" screenshots are in [`chapter-2/before/`](chapter-2/before/):

| File | What it shows |
|---|---|
| `01-cold-start-2s.jpg` | home 2 s after launch |
| `02-search-letter-tiles.jpg` | letter tiles standing in for icons in search |
| `03-app-page-screenshot-placeholders.jpg` | wrong-shaped screenshot boxes |
| `04-finding-the-right-files.jpg` | the long wait with no progress (and a letter icon) |
| `05-downloads-duplicate-errors.jpg` | errors shown twice, stale statuses |
| `06-ms-store-app-installer-36mb.jpg` | the Microsoft Store's 36 MB App Installer update |
| `07-offline-home.jpg` | offline home |
| `08-updates-amd-and-209mb-app-installer.jpg` | DanStore offering the AMD update and a 209 MB App Installer update |

## Timing table

| What | Microsoft Store | DanStore 1.0.0 today | Target for DanStore |
|---|---|---|---|
| Cold start: window on screen | 0.85–1.0 s (splash) | 0.8–1.0 s | ≤ 0.6 s |
| Cold start: search box usable | 2.1–2.5 s | 1.2–1.8 s | ≤ 1.0 s |
| Home: first real content | 2.3–3.0 s | 2.0 s (skeleton at 1.2 s) | ≤ 0.3 s from cache, ≤ 1.5 s fresh |
| Home: fully drawn | not finished at 10–16 s (hero and icons still blank) | 6.7 s (starter-pack icons arrive last, one at a time) | ≤ 2.5 s fresh |
| Apps (charts) page | titles 2.1–2.5 s, most icons still blank at 8.5 s | full grid with icons 1.5 s | ≤ 0.3 s from cache, ≤ 1 s fresh |
| Search: suggestions while typing | 0.46 s after the last key | none: search runs only on Enter | ≤ 0.3 s |
| Search: results after Enter | skeleton 0.43 s, text 2.4 s, images 4.4–5.6 s | skeleton 0.27 s, results 0.24–2.2 s, icons 4.1 s | ≤ 0.8 s, icons ≤ 1.5 s |
| App page, first visit (Netflix) | skeleton 1.4 s, content 1.8 s, settled 2.2 s | header 0.26 s, details 1.5 s, screenshots 3.4 s with a layout jump | details ≤ 0.8 s, no layout jump |
| App page, first visit (Spotify) | not measured cold | header 0.4 s, details 4.4 s | details ≤ 0.8 s |
| App page, revisit | 0.8–1.1 s | not measured | ≤ 0.3 s |
| Install click → first byte (Microsoft To Do) | 18.6 s; 64.6 s in a run that sat "Queued" for 53 s | 13.7 s; 28.9 s in a run that waited 23 s for the first byte | ≤ 2 s |
| "Finding the right files for this PC…" | (hidden inside "Preparing") | 4.7–11.9 s for To Do, more than 8 s for Spotify | < 1 s; 0 s when found ahead of time |
| Install total (To Do) | 66.8 s / 84.8 s (92 MB) | 60.3 s / 62.1 s (87 MB) | download time + ≤ 5 s |
| "Update all" → first byte | "Check for updates" still spinning at 60 s; updates then started on their own | 14.1 s for 2 updates | ≤ 1 s |
| Data for the App Installer 1.29 → 1.30 update | 36 MB | 209 MB | about what the Microsoft Store downloads |

Everyday download speed was the same in both stores: 2–3.5 MB/s, limited by the
line. DanStore's speed sagged in the last 10% of a file, falling from
3.4 MB/s to 0.25 MB/s while its last few pieces finished.

## Area by area

### Cold start
- **Microsoft Store:** splash at about 1 s and usable at 2.1–2.5 s. Hero art and many icons were still blank 10–16 s in.
- **DanStore:** window at 0.8–1.0 s and search usable at 1.2–1.8 s, then a skeleton. The first row arrives at 2.0 s, the hero at 2.9 s and starter-pack icons at 6.7 s. The "3 updates available" toast also lands at 6.7 s.
- **Gap:** nothing is cached between runs. Every start fetches home from scratch, and the pack icons are looked up one by one.
- **Fix:** keep the last home, charts and icon data on disk. Show them at once on start and refresh in the background. Batch the pack icon lookups into one parallel request.

### Home, charts and categories
- **Microsoft Store:** a big hero and rows, with skeletons shaped like the content.
- **DanStore:**
  - A rotating hero, starter packs and five rows.
  - Skeletons are flat pulsing blocks.
  - When an icon fails to load, a letter tile is shown, or "?" if the title has no letter (`Controls/AppIcon.cs`).
  - The hero rotates every 8 s even while you are using it.
  - Offline, home is empty apart from an error banner.
- **Gap:**
  - No cache, so an offline home is empty.
  - Placeholders don't match the shape of what replaces them.
  - Motion ignores Windows "Animation effects".
- **Fix:**
  - Cache home and charts on disk.
  - Shimmer skeletons shaped like tiles and rows.
  - Images fade in inside fixed-size boxes.
  - Pause the hero on hover and focus.
  - Respect reduced motion.

Charts: DanStore's Apps page drew a full grid with icons in 1.5 s. The
Microsoft Store showed titles at 2.1–2.5 s, but most of its icons were still
blank at 8.5 s. This is DanStore's clearest lead today. It still has no cache,
so a second visit costs the same 1.5 s.

### Search
- **Microsoft Store:** suggestions 0.46 s after typing stops. After Enter, a skeleton at 0.43 s and results at 2.4 s; card images take up to 5.6 s.
- **DanStore:**
  - Nothing happens until you press Enter. The query also runs with no cancellation (`ViewModels/SearchViewModel.cs:62`).
  - After Enter, a skeleton at 0.27 s and results in 0.24–2.2 s, depending on how fast Microsoft's search answers.
  - Icons show letter tiles for about 2 s, then swap.
  - Results come 20 at a time.
- **Gap:** no search as you type, no suggestions, and old searches aren't cancelled.
- **Fix:**
  - Search as you type, with a short debounce and suggestions under the box.
  - Cancel the previous query.
  - Prefetch the first result's details.
  - Cache icons by product so a known icon shows immediately.

### App page
- **Microsoft Store:** on a first visit, a skeleton at 1.4 s and full content at 1.8 s. A revisit takes 0.8–1.1 s.
- **DanStore:**
  - Title, icon and Install button appear at once from the search result (0.26–0.4 s). Details took 1.5 s for Netflix but 4.4 s for Spotify.
  - Screenshot placeholders are tall and narrow. When the real landscape images arrive, the strip jumps.
  - Nothing is prepared for installing: the click starts from zero.
- **Gap:** slow details on some apps, the layout jump, and no work done ahead of the click.
- **Fix:**
  - Fetch details when a card becomes visible or is hovered.
  - Size screenshot boxes from the image sizes the Store already gives us.
  - When the page opens, find the right files in the background, so Install starts downloading at once.

### Install
- **Microsoft Store:** "Preparing to download, Queued" for 17–53 s, then "Verifying dependencies", then "Reserving space". It shows bytes and percent, but no speed or time left.
- **DanStore:**
  - "Finding the right files for this PC…" for 4.7–11.9 s with no progress.
  - Then "Downloading…" with no bytes. In one run that lasted 23 s: the network was idle, then the file arrived at up to 27 MB/s.
  - Then "12.4 MB of 80 MB · 3.2 MB/s · 13 s left", and "Installing… 63%".
  - It was faster overall than the Microsoft Store in both runs.
- **Gap:**
  - The wait before the first byte is long and says nothing useful.
  - A stalled first byte isn't retried for 30 s.
  - The end of each download crawls.
- **Fix:**
  - Find files ahead of time and reuse the Windows Update session.
  - Run the catalog and session calls in parallel.
  - Staged, determinate progress: "Getting ready" under 1 s, then "Downloading 48 MB of 120 MB · 12 MB/s · 6 s left", then "Installing 63%". Move the bar smoothly between updates.
  - If the first byte doesn't come within a few seconds, open a second connection and keep whichever answers first.
  - When a connection finishes, let it take over half of the slowest remaining piece.

### Update one and update all
- **Microsoft Store:**
  - "Check for updates" was still spinning after 60 s. Then it downloaded the updates by itself.
  - It found App Installer as a 36 MB download, and an update for myHP (108 MB).
  - It did not offer the AMD Radeon Software update.
- **DanStore:**
  - "Update all" reached its first byte in 14.1 s.
  - It offered App Installer as 209 MB.
  - It missed the myHP update.
  - It offered AMD Radeon Software 10.26.20224.0, which Windows refuses on this PC. More on that below.
  - Updates are only checked while the window is open, every 6 hours.
  - The Updates page has no pause or cancel buttons.
- **Gap:**
  - It offers an update that can't install and misses one that can.
  - It downloads about six times more than needed for App Installer.
  - It starts slowly, and you can't control a running update from the Updates page.
- **Fix:**
  - Check for driver, hardware, Windows build, device family and architecture requirements before offering an update.
  - Find the files during the background check, so "Update all" starts downloading within about a second.
  - Show per-app and overall progress, small updates first, and pause and cancel buttons on the row.
  - Download only the parts of a package this PC needs (see "Download size" below).

### Pause, resume, cancel and the downloads queue
- **Microsoft Store:** one progress button per item. No speed, no time left, no reordering, and no way to keep the package file.
- **DanStore:**
  - Pause works straight away and keeps the bytes, and Cancel works.
  - Resume runs "Finding the right files for this PC…" again, and the bar drops back to zero until bytes flow.
  - After a restart, the list shows stale text:
    - a cancelled update still reads "Finding the right files for this PC…";
    - a finished install reads "Installing… 100%";
    - icons of updated apps point at a folder that no longer exists.
  - A failed job shows its error twice: once grey, once red.
  - "Downloads at once" applies only after a restart.
- **Gap:**
  - Resume isn't instant.
  - Statuses go stale.
  - Errors are duplicated.
  - No reordering.
- **Fix:**
  - Keep the found files and the progress, so Resume continues at once.
  - Save a clean final status for every job.
  - Show each error once.
  - Allow moving a job up or down.
  - Apply "Downloads at once" live.

### Library
- **DanStore:** lists installed apps. When an app is removed outside DanStore, it still shows "Installed" with an Open button until DanStore restarts. Navigating away and back doesn't help.
- **Gap:** no live view of what Windows installs and removes.
- **Fix:** listen to Windows' package catalogue events, and refresh the library and the buttons right away.

### Errors
- **Offline:** DanStore shows "The Store didn't answer. Couldn't reach the Store. Check your internet connection and try again." with Try again. That is good. But the page behind it is empty, and it doesn't retry by itself when the connection comes back. *Tested by pointing DanStore at a dead proxy; the PC's network was not turned off.*
- **Low disk:** not tested; the PC's disk was not filled. In the code, the downloader checks free space first and says exactly how much is needed (`Downloads/Downloader.cs:206`). Windows' own "disk full" codes have a clear message (`Platform/WindowsProblems.cs:66`).
- **An app that won't install (AMD Radeon Software 10.26.20224.0):**
  - Windows refuses it with 0x80073CFD. The package needs the AMD driver component `Advanced_Micro_Devices,_Inc.-UWPPair.inf` version 32.2620.0.0 or newer, and this PC doesn't have it.
  - DanStore downloads 312 MB, then says "Something this app needs isn't on this PC, or this version of Windows is too old for it."
  - It then retries the whole install "with every framework Windows Update offers", which fails the same way.
  - The message is shown twice on the same row.
  - The update stays offered, so "Update all" tries it again.
- **Fix:**
  - Read the driver and hardware dependencies before downloading.
  - Don't offer the update; if it is installed anyway, say "Update your AMD graphics driver first".
  - Never retry with all frameworks for a missing driver.
  - Show the message once.
  - Hold the update until the driver changes.

### Settings
- **DanStore:**
  - Theme (System, Light, Dark).
  - Install scope, provision for all users, open after install, keep installer files, download folder.
  - "Fix Windows settings that block installs" and Check this PC.
  - Connections per download, downloads at once, speed limit.
  - Automatic update checks, automatic installs, notifications.
- **Missing:**
  - Keep running in the tray while jobs run.
  - Finish updates at sign-in.
  - Pause on metered connections.
  - Reduce motion.
  - Choose a version or architecture.
  - Keep the package file for one app only.

### Notifications, taskbar, tray and closing
- **DanStore:**
  - In-app toasts only. Nobody sees them while the window is minimised, and they vanish after 6–10 s.
  - No Windows notifications, no taskbar progress and no tray icon.
  - Closing with a job running asks "Quit DanStore? … Downloads pick up where they left off next time." Quitting and starting again resumed the job, which is good.
  - The close prompt also appears when Windows is shutting down or signing out, which blocks the shutdown.
- **Microsoft Store:** keeps downloading in the background and shows Windows notifications.
- **Fix:**
  - When a job is running, closing the window keeps DanStore in the tray until it finishes. This has a setting to turn it off.
  - Quitting from the tray pauses cleanly and resumes next time.
  - Optionally finish updates at sign-in.
  - Keep the PC awake during an install.
  - Respect metered connections.
  - Taskbar progress, and a Windows notification when a job finishes or fails.
  - Never block a Windows shutdown.

### Keyboard and screen readers
- **Microsoft Store:** names every result for screen readers, for example "Spotify - Music and Podcasts. 114 total ratings. Average rating of 4.7 out of five stars. Owned".
- **DanStore:**
  - The app has no accessibility names anywhere, so screen readers hear class names. The navigation buttons say "Avalonia.Controls.Panel", the back button "Avalonia.Controls.PathIcon", and icons "DanStore.App.Controls.AppIcon". Search results have no name at all.
  - Progress bars read "0.48".
  - Status changes and toasts are not announced.
  - Pages have no headings.
  - Focus doesn't move after navigation, and Tab starts in the title bar.
  - Rows have no arrow-key movement, so Home has about 250 tab stops.
  - The hero rotation destroys a focused button.
  - Keyboard shortcuts exist: Ctrl+K, Ctrl+1–5, Alt+Left, Esc and Ctrl+J.
- **Fix:**
  - Combined names for cards ("Spotify, Spotify AB. 4.4 stars. Free. Installed").
  - Names on every icon button ("Pause Spotify").
  - Labels for every switch, slider and box.
  - Polite live regions for status text, and assertive ones for errors.
  - Headings, focus moved to the page heading after navigation, and arrow keys in rows.
  - Pause the hero when it has focus.

### Light, dark, high contrast and motion
- **DanStore:**
  - Light and dark both look right, and "System" follows Windows live.
  - The accent colour is fixed instead of the Windows accent.
  - There is no high-contrast support.
  - Two contrast failures:
    - the danger button in dark mode is about 2:1;
    - light-mode captions are about 3.4:1.
  - About a dozen animations, including an endless skeleton pulse, ignore Windows "Animation effects".
- **Fix:**
  - Use the system accent.
  - Add a high-contrast palette.
  - Fix the two contrast failures.
  - Add one reduced-motion switch that follows Windows.

### Resizing and high DPI
- **DanStore:**
  - Minimum size is 780×540, and it is DPI-aware per monitor. Settings and pages reflow well when narrow.
  - The Library filter row overflows at the minimum width.
  - Images are decoded at a fixed 2×, so they soften above 200% scaling.
  - Trimmed titles have no tooltip.
- **Fix:**
  - Let the Library filters wrap.
  - Decode images at the window's real scale.
  - Add tooltips to trimmed titles.

## Download size

<!-- filled in below from the resolve measurements -->

## The CI failure (deploy-frontend run 48198364409)

The Windows job failed at "A hosts file that blocks the Store is explained and
fixed" with "HEIF Image Extension: Windows Update answered HTTP 400." after
`DanStore repair`.

**Cause:**
- Microsoft's Windows Update service for the Store (fe3cr.delivery.mp.microsoft.com) was degraded from about 00:45 to 01:25 UTC that night.
- In that window, one of its replies was HTTP 400. This PC got the same 400 six minutes earlier (`WindowsAppRuntime.2: Windows Update answered HTTP 400`), with no repair involved.
- DanStore treats any 400 from that service as final. It never retries with a fresh session, and it throws away which of the three calls failed, the reply body and the request ID.
- Repair played no part: it only commented out two lines in the hosts file, and fe3cr was never in it.
- The three passing runs that night used the same image and the same code; they just ran before the outage.

**Fix (in DanStore, not the workflow):**
- Name each call in errors.
- Log the status, the reply and the request ID.
- Retry 400 and 5xx once with a fresh session.
- Drop a cached session after any failure.
- Fail fast on connections that hang.
- Unit tests with a fake server cover each case.

## Prioritised plan

Every part ships as its own small pull request into a `chapter-2` branch, so
master — and so the website and the published downloads — changes only once,
in a final release pull request (version 1.1.0) that needs the owner's yes.

1. **Store reliability and the CI failure.**
   - Name each Windows Update call in errors, and log the status, reply and request ID.
   - Retry 400 and 5xx once with a fresh session, and drop a cached session after any failure.
   - Fail fast on hung connections.
   - Tests use a fake server.
2. **Updates you can trust.**
   - Read driver, hardware, Windows build, device family and architecture requirements before offering or downloading anything.
   - Hide updates that can't install, and explain why in plain words ("Update your AMD graphics driver first").
   - No full-framework retry for a missing driver.
   - Each error shown once.
   - A failed update is held until something changes.
   - Find the updates DanStore misses today (myHP).
3. **Installs that start at once, with real progress.**
   - Find the files when the app page opens, and during the background update check.
   - Reuse the Windows Update session, and run independent calls in parallel.
   - Staged progress: "Getting ready", then "Downloading 48 MB of 120 MB · 12 MB/s · 6 s left", then "Installing 63%". The bar moves smoothly.
   - If the first byte stalls, a second connection races the first.
   - Connections that finish take over part of the slowest remaining piece.
   - Resume continues at once.
   - "Update all" starts within about a second, with per-app and overall progress and small updates first.
4. **Smaller downloads.** Download only the parts of a package this PC needs. Every block is checked against Microsoft's signed list of SHA-256 block hashes, and anything that can't be checked falls back to the full file.
5. **Keeps working in the background.**
   - Tray while jobs run (with a setting), and quitting from the tray pauses cleanly and resumes next time.
   - Optionally finish updates at sign-in.
   - Keep the PC awake while installing, and respect metered connections.
   - Windows notifications and taskbar progress.
   - The library follows what Windows installs and removes.
   - Never block shutdown, and no stale statuses after a restart.
6. **Fast, smooth browsing.**
   - Home, charts and icons cached on disk: shown at once, then refreshed.
   - Search as you type, with suggestions and cancellation.
   - Shimmer skeletons shaped like the content, and images that fade in without moving the layout.
   - No "?" tiles.
   - Follow Windows "Animation effects".
   - The hero pauses on hover and focus.
7. **Accessibility and keyboard.**
   - Names and live regions for screen readers, and headings.
   - Focus moves sensibly after navigation, with arrow keys in rows.
   - High contrast, the system accent colour, and the two contrast fixes.
8. **The website.**
   - Redesign StoreWeb to match the app: Fluent, light and dark, same motion.
   - A strong /windows page with real screenshots of the new app and an honest comparison with the Microsoft Store.
   - Fast (Lighthouse) and good on phones.
   - Every route, rewrite, redirect, SEO page and /downloads/windows/ keeps working.
9. **Release 1.1.0.** Version, release notes, timing table measured again, and after screenshots. After the merge, check the live latest.json, its signature and the checksums.

## What the Microsoft Store does badly, and DanStore should beat

1. **Slow and silent.**
   - "Queued" for 17–53 s with nothing happening.
   - "Check for updates" spins for over a minute.
   - The home page is still blank after 10 s.
2. **Vague errors.** Failures show a code and "Try again", rarely what to do about it.
3. **No real queue control.** You can't reorder, set how many run at once, or limit bandwidth.
4. **No speed or time left.** It shows "13.55 MB of 36.00 MB downloaded" and nothing else.
5. **No version or architecture choice.** You get what it picks.
6. **You can't keep the package file** to install on another PC or offline.
7. **Weak command line.** There isn't one for the Store itself; winget covers only part of the catalogue.
8. **It hides why something fails, or why it isn't offered.** For example, it silently skips the AMD update with no explanation.

DanStore already beats it on items 3, 4, 6 and 7 (queue settings, speed and
time left, "Download installer files", and `DanStore install/update/check/repair`),
and on total install time. It has no version or architecture choice yet
(item 5). It loses today on:
- the wait before the first byte;
- offering updates that can't install;
- update download size;
- missing a few updates;
- accessibility.
