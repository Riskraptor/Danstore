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
| Data for the App Installer 1.29 → 1.30 update | 36 MB (only the changed blocks) | 209 MB (the whole bundle, for every kind of PC) | 61 MB (only this PC's parts) |
| Data for a fresh To Do install | 92 MB | 87 MB | 28 MB (only this PC's parts) |

Sizes are in megabytes as Windows Explorer and the Microsoft Store show them
(1 MB = 1,048,576 bytes); DanStore uses the same units.

Everyday download speed was the same in both stores: 2–3.5 MB/s, limited by the
line. DanStore's speed sagged in the last 10% of a file, falling from
3.4 MB/s to 0.25 MB/s while its last few pieces finished.

## After: DanStore 1.1.0

Measured on 9 December 2026, in the afternoon, on the same PC with the same
method: `vtimer`, plus the times DanStore writes to its log. The copy measured
was the native release build of `c2-polish` at `c3a4fc3`, which is `chapter-2`
(#50–#57) plus #58's first two commits. It ran with its own data folder. The
later commits change words and layout, not timings.

The line was slower and flakier than in the morning. Downloads ran at
1.3–1.6 MB/s instead of 2–3.5 MB/s, and some answers from Microsoft's search
server took up to 7.9 s. So the Microsoft Store was timed again on the same
line, back to back with DanStore, for the To Do install, search and
suggestions; those rows say "today". Its other numbers are from the morning.

| What | Microsoft Store | DanStore 1.0.0 | DanStore 1.1.0 | Target |
|---|---|---|---|---|
| Cold start: window on screen | 0.85–1.0 s (splash) | 0.8–1.0 s | 0.63–0.73 s (5 runs) | ≤ 0.6 s |
| Cold start: search box usable | 2.1–2.5 s | 1.2–1.8 s | 0.63–0.73 s, as the window appears | ≤ 1.0 s |
| Home: first real content | 2.3–3.0 s | 2.0 s (skeleton at 1.2 s) | 0.63–0.73 s: the window opens with the starter packs (from disk) | ≤ 0.3 s from cache, ≤ 1.5 s fresh |
| Home: fully drawn | not finished at 10–16 s | 6.7 s | 1.06–1.32 s, banner and rows included | ≤ 2.5 s fresh |
| Apps (charts) page | titles 2.1–2.5 s, most icons blank at 8.5 s | full grid with icons 1.5 s | full grid with icons 0.48 s (from disk, refreshed behind it) | ≤ 0.3 s from cache, ≤ 1 s fresh |
| Search: suggestions while typing | 0.46 s after the last key; today recent searches at 0.2 s, suggestions at 0.6 s, their icons still blank at 4 s | none | 0.6 s after the last key, with icons | ≤ 0.3 s |
| Search: results after Enter | skeleton 0.43 s, text 2.4 s, images 4.4–5.6 s; today still placeholders at 8 s for "netflix" | skeleton 0.27 s, results 0.24–2.2 s, icons 4.1 s | results 0.2 s (words the server had seen) and 1.0 s (new words), medians of 15 searches each; icons settled 1.8–3.5 s | ≤ 0.8 s, icons ≤ 1.5 s |
| App page, first visit | skeleton 1.4 s, content 1.8 s, settled 2.2 s (Netflix) | header 0.26 s, details 1.5 s, screenshots 3.4 s with a layout jump | details 0.5–0.7 s (Netflix, Spotify, WhatsApp), screenshots 0.7 s (Spotify, WhatsApp) to 3.3 s (Netflix), no layout jump; once 3.1 s when the server was slow | details ≤ 0.8 s, no layout jump |
| App page, revisit | 0.8–1.1 s | not measured | 0.2–0.3 s | ≤ 0.3 s |
| Install click → first byte (To Do) | 18.6 s; 64.6 s; today 7.4 s (its status first showed bytes) | 13.7 s; 28.9 s | **0.26 s** | ≤ 2 s |
| "Finding the right files" | hidden inside "Preparing" | 4.7–11.9 s | 0 s at the click: found while the page was open (7.4 s, in the background) | < 1 s; 0 s when found ahead |
| Install total (To Do) | 66.8 s / 84.8 s (92 MB); today **107.3 s** (86.8 MB) | 60.3 s / 62.1 s (87 MB) | **24.5 s** (27.9 MB at 1.3 MB/s) | download time + ≤ 5 s |
| Data for a fresh To Do install | 92 MB; today 86.8 MB | 87 MB | **27.9 MB**: 3 of the bundle's 138 packages | 28 MB |
| "Update all" → first byte | still checking at 60 s | 14.1 s for 2 updates | **1.04 s** (Feedback Hub; the update check had found its files 2.9 min earlier) | ≤ 1 s |
| "Update all" → done (Feedback Hub) | not measured | not measured | 33.6 s (44.2 MB at 1.55 MB/s) | — |
| Data for one update (App Installer 1.29 → 1.30) | 36 MB (changed blocks only) | 209 MB | 209 MB: unchanged, see below | only this PC's parts |

**Met:** every speed target but two. The window appears in 0.63–0.73 s
against a target of 0.6 s. Suggestions come 0.6 s after the last key, against
0.3 s; that is as fast as the Microsoft Store's, which today showed recent
searches at once and real suggestions at the same 0.6 s.

### What each part of the plan delivered

| Plan item | Pull request | Status |
|---|---|---|
| 1. Store reliability and the CI failure | #50 | done |
| 2. Updates you can trust | #52 | done, except myHP (see below) |
| 3. Installs that start at once | #53 | done |
| 4. Smaller downloads | #54 | done for apps installed from parts; apps Windows installed from a whole bundle still update as a whole bundle |
| 5. Keeps working in the background | #51 | done |
| 6. Fast, smooth browsing | #56 | done |
| 7. Accessibility and keyboard | #57 | done |
| 8. The website | #55 | done |
| Small details, side by side with the Microsoft Store | #58 | done: a short hover card, plain words, long names that fit, search results ready when Enter is pressed, the version an update really installs |
| Microsoft Store links open in DanStore | #59 | done: choose DanStore once in Windows' Default apps |
| Search results as tiles, with a switch to a list | #60 | done |
| Code signing for the app, setup and uninstaller | #61 | ready; signs once the certificate's secrets are added (docs/code-signing.md) |
| Downloads: one line per app, a queue you can reorder, honest installer words | #62 | done |
| Visual Studio Code installs, and every desktop installer runs as its maker intends: no surprise restarts, no needless administrator prompt, never in a language you don't read | #63 | done |
| App pages and browsing: requirements checked against this PC, trailers, ratings and reviews, "only the Microsoft Store" said before the click, categories and charts that keep going | #64 | done |
| Apps kept up to date while DanStore is closed; downloads wait out a lost connection | #65 | done |
| Every failure said plainly: open apps aren't closed for an update, a needed restart is said, a running installer isn't "cancelled", a locked file isn't a network problem, a Wi-Fi sign-in page isn't a "damaged" download, space for every download, leftovers cleaned, uninstalls in their own words, a failed self-update says so | #66 | done |
| Found while checking the release on this PC (below): a dropped request said "check your internet connection" while the PC was online, one lost request left a picture blank, Visual Studio Code's line showed the Store listing's version, a "Release date 30 Dec 9998", a test copy with its own data folder re-pointed the update task | the release pull request | done |
| 9. Release 1.1.0 | this document, then the release pull request (#67) | done: released on 2026-12-09 |

### Still behind the Microsoft Store

- **Update size for apps Windows installed from a whole bundle.** 25 of this
  PC's 39 Store apps, App Installer among them. Windows refuses their parts
  (0x80073CF3), so DanStore downloads the whole bundle: 209 MB for App
  Installer, where the Microsoft Store downloads only the changed blocks
  (36 MB). Block-level updates are the next step.
- **myHP.** The newer version is still offered only under this PC's own identity.
- **Requests to the Store's servers that get no answer.** Twice today a page
  failed with "net_http_client_execution_error" (three tries inside two
  seconds) while the same server answered PowerShell in about a second.
  1.1.0 now rides over it: the page keeps its spinner and asks again after
  2 s and 6 s, pictures are asked for again after 1 s and 4 s, and only then
  does it say the Store didn't answer (without blaming the internet
  connection when Windows says the PC is online). Why the requests drop is
  not known yet; the log now names the cause (the connection, the TLS
  handshake or the server) so the next one can be traced.
- **No version or processor choice** (the Microsoft Store has none either).

### Checked on this PC for the release

On the evening of 9 December 2026 the release build (native, version 1.1.0,
with its own data folder) was run on this PC beside the installed 1.0.0.

- **Visual Studio Code**, which 1.0.0 failed with "installer cancelled", was
  installed from a Store link (`danstore://install/XP9KHM4BK9FZ7Q`). The
  Store's installer for it only downloads VS Code's real setup, so DanStore
  downloaded that itself: 248 MB in 323 s (786 KB/s on the evening's slow
  line), checked against its SHA-256. The setup ran silently for 66 s and
  exited with 0; the line ends "Installed", version 1.150.0, 411.8 s after
  the click, and `Code.exe` is in place. The first bytes came 23.7 s after
  the click, because that evening every TLS handshake took 1.4–8.7 s.
- **Updates.** The AMD Radeon Software update that failed in 1.0.0 is no
  longer offered. Its page says why: version 10.26.20224.0 needs AMD graphics
  driver 32.2620 and this PC has 32.2520, so the driver comes first. Feedback
  Hub's newer listing is not offered either: Windows Update has nothing newer
  for this PC. The Updates page says "You're up to date".
- **Store links and a second launch.** `danstore://downloads`,
  `danstore://updates` and `danstore://app/<id>`, passed to a second launch,
  went to the copy already running.
- **Cold start**, from DanStore's own log on the final build, 5 runs each
  (a different method from the frame captures above, so about 0.1 s apart
  from them):

  | | Window opens | Home drawn (first frame) | Search box usable | Home complete |
  |---|---|---|---|---|
  | Empty data folder | 0.67–0.71 s | 0.75–0.92 s | 0.76–0.97 s | 2.3–5.3 s |
  | Data folder from earlier runs | 0.67–0.68 s | 0.84–0.88 s | 0.79–0.89 s | 1.5–4.9 s |

  "Home complete" waits for the Store's banner and rows; it was slow on
  that evening's line.

Found and fixed while checking (in the release pull request):

- A page whose requests got no answer said "Couldn't reach the Store. Check
  your internet connection" while the internet worked: three quick tries
  failed within two seconds and the page gave up. It now keeps its spinner
  and asks again after 2 s and 6 s, and if the Store still doesn't answer
  it says so without blaming the connection.
- Pictures are asked for again after a dropped request (1 s, then 4 s), so
  one lost request no longer leaves a screenshot blank.
- Visual Studio Code's line showed the Store listing's version (1.113.0)
  while its setup installs 1.150.0; it now shows the setup's own.
- App pages showed the Store's "no date", 30 December 9998, as the release
  date.
- A copy started with its own data folder (`DANSTORE_DATA`, as these checks
  use) re-pointed the everyday copy's update task and sign-in start to
  itself; such copies now leave both alone.

### After screenshots

In [`chapter-2/after/`](chapter-2/after/), all from the runs above:

| File | What it shows |
|---|---|
| `01-cold-start-1.2s.jpg` | home fully drawn 1.2 s after launch (before: `01-cold-start-2s.jpg`) |
| `02-search-real-icons.jpg` | search results with real icons, no letter tiles |
| `03-app-page-0.7s.jpg` | Spotify's page complete, screenshots included, 0.71 s after Enter |
| `04-install-28mb.jpg` | installing To Do: 27.9 MB for this PC, with speed and time left (the page's pictures failed to load on this run, see above) |
| `05-downloads.jpg` | the finished installs and updates, one line each |
| `06-apps-page-0.5s.jpg` | the top apps page, icons and all, 0.48 s after opening it |
| `07-updates-up-to-date.jpg` | Updates after Feedback Hub's update: nothing offered that can't install (before: the AMD update and a 209 MB App Installer) |
| `08-vscode-installed-1.150.jpg` | Visual Studio Code installed from a Store link, version 1.150.0 (the release check above) |
| `09-amd-update-needs-newer-driver.jpg` | AMD Radeon Software's page saying why its newer version isn't offered |
| `hover-card-and-pack-text.jpg` | the short hover card and the starter packs' full text (#58) |
| `app-page-narrow-window.jpg` | an app page in the narrowest window (#58) |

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
- **Why the wait is long:**
  - This network often loses the first packet of a new connection to Microsoft's servers. Windows tries again after 1, 3, 7 and 15 seconds, so roughly a quarter of new connections took 7, 15 or 21 seconds to open, and some failed. One took 28 seconds.
  - DanStore gives up on a connection after exactly 15 seconds, the moment Windows' fourth try would have worked. It then waits and opens another slow connection. That is the 23 seconds with no bytes: a 15-second timeout, a pause, and a 7-second connect. Microsoft's download servers themselves answered within 0.2–1.2 s every time.
  - DanStore closes idle connections after a minute, so almost every click opens new ones and takes that risk again. It also uses HTTP/1.1, although both Store services offer HTTP/2.
  - Finding the files makes four calls one after another. Two of them (the catalogue and the Windows Update session) don't depend on each other. The catalogue is fetched again even though the app page already has it.
  - Measured on this PC (milliseconds, first try → later tries):

    | Step | To Do | App Installer | myHP | Spotify |
    |---|---|---|---|---|
    | Catalogue | 3,149 → 674–741 | 1,245 → 1,007–1,065 | 1,309 → 408–678 | 4,583 → 412–432 |
    | Windows Update session | 2,765 → kept | 15,031 (timed out) + 8,629 → kept | 952 → kept | three 15 s timeouts → 889 |
    | Find the update files | 6,341 → 5,434–10,189 | 5,138 → 1,847–3,854 | 1,805 → 644–728 | not reached → 1,518–2,788 |
    | Get download links (per file, in parallel) | 2,189 → 558–971 | 297 → 279–886 | 329 → 301–320 | not reached → 301–588 |
    | **Total** | **14.7 s → 6.8–11.9 s** | **31.0 s → 3.8–5.2 s** | **4.7 s → 1.5–1.7 s** | **failed at 51.8 s → 3.6 s** |

  - Microsoft's server time for "Find the update files" also varies a lot: from 0.3 s to 12.2 s before the first byte of its reply, on good connections.
- **Gap:**
  - The wait before the first byte is long and says nothing useful.
  - A stalled first byte isn't retried for 30 s.
  - The end of each download crawls.
- **Fix:**
  - Race connections: if one hasn't opened after about a second, start a second, and at three seconds a third, and keep the first that opens. No hard 15-second cut-off.
  - Use HTTP/2 for the Store services, keep connections open for minutes, and open them early (at start-up and when an app page opens).
  - Find files ahead of time and reuse the Windows Update session (kept on disk between runs).
  - Run the catalogue and session calls in parallel, and reuse the catalogue the app page already fetched.
  - Skip the extra "how big is it?" request when the size is already known.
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
  - It missed the myHP update. The catalogue, the storefront and Windows Update all still hand DanStore the older myHP (63.52647.16546.0) when asked anonymously, even with this PC's real details. The newer version (64.52649.16993.0) is being rolled out to chosen devices, so only a request made under this PC's own identity sees it. Windows has a way to ask that (the Store's update search for installed apps); it needs testing.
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
  - **Why it was offered:** the requirement is in data DanStore already downloads. Every package in the catalogue (and in the Windows Update reply) has a `driverDependencies` list: version 10.26.20224.0 needs `Advanced_Micro_Devices,_Inc.-UWPPair.inf` 32.2620.0.0, and 10.25.20179.0 needs 32.2520.0.0. DanStore reads only the list of packages in a bundle and ignores this. This PC has that driver component at 32.2520.0.0 (device "AMD-UWP Version Control"), so the version already installed, 10.25.20179.0, is the newest it can run.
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

Store apps usually come as one bundle that holds a copy of the app for every
kind of PC (x64, x86 and Arm64), plus pieces for every screen size and
language. Windows needs only one copy of the app and a few small pieces. The
Microsoft Store downloads just those, and for updates only the blocks that
changed. DanStore downloads the whole bundle.

| Package | Whole bundle (what DanStore downloads) | What an x64 PC needs | Microsoft Store |
|---|---|---|---|
| App Installer 1.30.320.0 | 209.0 MB: x64 60.1 MB, x86 56.4 MB, Arm64 59.5 MB, three placeholder copies of about 8–10 MB, about 80 languages and 4 screen sizes | 60.7 MB (29%): the x64 app plus the 125% and 150% screen-size pieces | 36 MB as an update from 1.29.380.0: only the changed 64 KB blocks |
| Microsoft To Do 2.182.9283.0 | 86.8 MB: x64 27.7 MB, x86 25.4 MB, Arm64 25.2 MB, placeholders, about 65 languages | 27.9 MB (32%) | 92 MB for a fresh install |

What was checked:

- Reading what's inside a bundle takes 16–25 small range requests and
  140–430 KB, so it costs well under a second on a warm connection.
- **The parts can be checked as strictly as the whole file.** The bundle's
  signature (Microsoft Corporation, chaining to Microsoft Root 2011) covers a
  block map, which covers the bundle's manifest, which lists the exact position
  and size of every part. Each part is itself a complete package with its own
  Microsoft signature and a SHA-256 hash for every 64 KB block. For To Do, all
  229 files (77.9 MB unpacked) of the x64 part matched their block hashes, with
  nothing missing and nothing extra. The test compared hashes and certificates;
  the shipped code must also run the full signature check. Windows checks the
  signature again when it installs.
- Microsoft's whole-file hash covers the whole bundle, so it can't check a
  partial download. The parts are checked with their own signatures and block
  hashes instead. If anything doesn't check out, DanStore falls back to the
  whole bundle and today's whole-file check.
- Microsoft's 36 MB App Installer update is a block-level difference: 36.3 MB
  of changed blocks from the installed 1.29.380.0. From 1.30.310.0 it would be
  only about 7 MB. DanStore could do this too later; it is a bigger change and is not part
  of 1.1.0.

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
