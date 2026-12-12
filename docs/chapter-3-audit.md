# Chapter 3 audit: DanStore 1.2.0

Measured on 11 December 2026, the day DanStore 1.2.0 shipped, on the project
PC: Windows 11 build 26300, x64, the same PC as chapter 2. The copy measured
was the one installed in `%LOCALAPPDATA%\Programs\DanStore`, with its
everyday data folder, not a test folder. It was 1.1.0 (1.1.0+1c859b55) at
first, then 1.2.0 (1.2.0+733d4c70) once it had updated itself. The checks ran
in the evening.

## What chapter 3 set out to do

The owner wants DanStore to be clearly better than the Microsoft Store, not
just as good. Three things held it back:

- **The website.** Visitors said it looked "funny" and AI-made. On every
  visit it fetched two app charts and about 20 icons, and quietly downloaded
  23 files (884 KB) in the background, though most visitors came to search
  for one app. Website visitors also didn't learn that the Windows app exists.
- **The app.** The app page had most of the Store's content but not its
  look. Moving between pages was rough: every page was rebuilt from scratch,
  Back forgot where you had scrolled to, and there was no Forward.
- **Feedback.** Nobody could report a broken install, a scam listing or a
  bug, or suggest an app, except by messaging the owner on WhatsApp.

So the goals were:

1. an app page like the Microsoft Store's;
2. Back that is instant and keeps your place, a Forward, and page changes
   that move the Windows 11 way;
3. reports and suggestions, in the app and on the website, landing in a
   private list on GitHub;
4. a website in the app's own Store style, which loads almost nothing until
   someone searches and tells Windows visitors about the app at once;
5. a deep bug sweep.

Installs, updates, signatures and SHA-256 checks were left exactly as they
were.

## How the numbers were taken

Chapter 2's timing tool, `vtimer`, presses keys and brings windows to the
front. That can't be used while the owner is working at the PC. So this
chapter used a new tool, `qdrive`, kept outside the repo. It:

- never uses the keyboard or mouse. It drives DanStore only through UI
  Automation, the same Windows interface a screen reader uses: it presses
  buttons and fills in text that way;
- starts DanStore without bringing it to the front, behind other windows;
- captures only DanStore's own window, about 10 times a second, even when
  other windows cover it.

Each time below is when the tool *saw* the event, so it can be up to about
0.1 s later than the event itself. "Settled" means the last frame that
changed. Search results can only be opened from the search box by pressing
Enter, which the tool never does, so they were opened with the link
`danstore://search/spotify`, handed to the running copy.

Cold starts were run three times on each version; every other row is a
single run. Read a single run as a sign, not a firm number.

The first try was made with the owner at the PC. About 1.9 s after launch,
DanStore 1.1.0 made itself the active window, even though it had been
started "show, don't activate" and sent behind other windows. The tool
stopped and closed it at once. Everything below was measured while the owner
stepped away, in a stretch of about 20 minutes they agreed to.

Home keeps changing until about 9 s in both versions. That is the banner
turning, not loading, so this time there is no "Home fully drawn" row.

## Timing table

| What | Microsoft Store (chapter 2) | DanStore 1.1.0 (chapter 2) | DanStore 1.1.0 (today) | DanStore 1.2.0 (today) |
|---|---|---|---|---|
| Cold start: window on screen | 0.85–1.0 s (splash) | 0.63–0.73 s (5 runs) | 1.24, 1.39 and 0.67 s | 0.68, 0.67 and 0.71 s |
| Cold start: first picture | 2.3–3.0 s (first real content, see note) | 0.63–0.73 s (first real content, with the window) | 1.91, 1.82 and 1.08 s | 1.08, 1.12 and 1.09 s |
| Cold start: search box usable | 2.1–2.5 s | 0.63–0.73 s, as the window appears | 1.79, 1.97 and 1.16 s | 1.16, 1.20 and 1.17 s |
| Start straight to an app page (Netflix, from a `danstore://app/` link), settled | not measured | not measured | 2.55 s | 1.69 s |
| Apps (charts) page | titles 2.1–2.5 s, most icons blank at 8.5 s | full grid with icons 0.48 s (from disk, refreshed behind it) | not measured | settled 0.68 s |
| App page, first visit | skeleton 1.4 s, content 1.8 s, settled 2.2 s (Netflix) | details 0.5–0.7 s (Netflix, Spotify, WhatsApp); screenshots 0.7 s (Spotify, WhatsApp) to 3.3 s (Netflix) | not measured | settled 1.70 s (Spotify, opened from a search suggestion) |
| App page, revisit | 0.8–1.1 s | 0.2–0.3 s | not measured | settled 0.39 s (Spotify, from the results) |
| Back, from the Spotify page | not measured | not measured | not measured | settled 0.22 s |
| Search results | skeleton 0.43 s, text 2.4 s, images 4.4–5.6 s | results 0.2 s (words the server had seen) and 1.0 s (new words); icons settled 1.8–3.5 s | not measured | settled 0.55 s ("spotify", opened with a link) |
| Self-update: Update pressed → the new version's window | not measured | not measured | — | **19 s**, from Update on 1.1.0's "DanStore 1.2.0 is available" notice to 1.2.0's window |
| Report sent → "Thanks" (app) | not measured | no way to report | no way to report | **3.0 s** |
| Report sent → "Thanks" (website, released with 1.2.0) | not measured | no feedback page | no feedback page | about 5–9 s on "Sending…" |

Note: chapter 2 had no "first picture" row. Its nearest, "Home: first real
content", is shown in that row.

How to read this:

- **Start-up is the same speed.** Today's first two 1.1.0 starts (1.24 and
  1.39 s) were the first launches of the day, before Windows had DanStore's
  files in memory. The third, 0.67 s, matches 1.2.0's 0.67–0.71 s and
  chapter 2's 0.63–0.73 s. So 1.2.0 starts no faster than 1.1.0, and no gain
  is claimed.
- **Starting straight on an app page is quicker:** 1.69 s against 2.55 s.
  That is one run each, so it is a good sign, not a proven gain.
- **Today's tool measures differently from chapter 2's.** Chapter 2 timed
  moments such as "details shown" or "first real content". Today's tool
  waits for the last frame that changes, which includes pictures still
  arriving, and it reports what it saw, up to 0.1 s late. So compare the two
  "today" columns with each other, and chapter 2's columns with each other,
  but not one method with the other. For example, today's 1.70 s for a first
  app page visit does not mean 1.2.0 is slower than chapter 2's 0.5–0.7 s:
  one is "settled", the other "details shown".
- **What wasn't timed today:** 1.1.0's pages inside the app (the update came
  first), and installs and "Update all" (nothing was installed during the
  run, and Microsoft To Do, chapter 2's test app, isn't on this PC). The
  Microsoft Store was not timed again.

## What each part of the plan delivered

Pull requests #70, #71 and #72 went into the `chapter-3` branch, so nothing
was published until #73 brought it all to master.

| Plan item | Pull request | Status |
|---|---|---|
| 1. Reports and suggestions reach a private list on GitHub (the backend) | #70 | done; live, and its self-check says it is ready |
| 2. The website passes the app's reports on to the backend | #70 | done; two other addresses were fixed after the release (#74) |
| 3. The website in the app's Microsoft Store style | #71 | done |
| 4. A quiet home page, fewer requests, and a "Get DanStore for Windows" card | #71 | done |
| 5. A Store-style product page on the website | #71 | done |
| 6. The feedback page on the website | #71 | done |
| 7. An app page like the Microsoft Store's | #72 | done; the app's own colour rarely shows (below) |
| 8. Smooth navigation: Back keeps your place, Forward, Windows 11 page moves | #72 | done |
| 9. Report and suggest in the app | #72 | done |
| 10. The bug sweep, then 1.2.0 | #72 | done |
| Trailers and the picture viewer, checked end to end at the owner's request | #72 | done; a few browser checks are left (see "Still open") |
| Release 1.2.0: chapter 3 into master | #73 | done, merged 11 December 2026 at 10:09 UTC |
| Found after the release: two nested website addresses | #74 | done, merged at 14:25 UTC |
| The website's pictures of the Windows app, taken again from 1.2.0 | — | open |

### In the app

- **The app page** now has the Microsoft Store's shape. On wide windows a
  panel on the left stays put: the icon, name, publisher, rating, the Get
  button with its "…" menu, the age rating and the safety note. The right
  side scrolls: trailers and screenshots in one row, the short description,
  the full description, what's new, the requirements checked against this
  PC, ratings and reviews, "People also like", and "Additional information"
  in the Store's grid, ending with "Report this app". On narrow windows a
  slim bar with the Get button slides in once the header scrolls away. Share
  copies the website's link to the app.
  - "People also like" uses the Store's own related-apps list. When there
    is none, it shows the most popular free apps in the same category.
  - The left panel was meant to take each app's own colour. In practice the
    Store sends plain white for nearly every app, so DanStore shows the
    app's artwork behind the top of the page instead. The release notes say
    exactly that.
- **Navigation.** DanStore keeps the current page, the last 5 pages behind
  it and up to 2 ahead ready, so Back shows the same page at once: same
  scroll position, same open sections, same pictures. Older pages are
  rebuilt with their scroll position put back. Forward is Alt+Right or the
  mouse's forward button; like the Store, there is no on-screen Forward
  button. A new page rises and fades in over about a quarter of a second;
  Back is a quick fade; and nothing moves when Windows' animation effects
  are off.
  - In the timing test run while it was built (not a window on screen), Back
    to an app page took about 60 ms instead of about 210 ms. With 8 app
    pages open, the kept pages added 49 MB (57 MB at worst), inside the
    60 MB the plan allowed. The number kept was then limited to 5 back and 2
    ahead; the memory figure after that change was not recorded.
- **Trailers and the picture viewer.** Partway through, the owner asked for
  the video and photo previews to be checked end to end. That check found:
  - trailers in the browser started at 320×180 and stayed there for 30 s or
    more, and likely didn't play at all in Firefox;
  - the viewer showed nothing while a picture loaded, and nothing ever if
    it failed (Gaming Services' small picture was always blank);
  - the keyboard fell out of the viewer at the first and last picture;
  - pictures were decoded up to 18 times bigger than needed and kept:
    122 MB after 12 pictures.

  Now:
  - trailers open DanStore's own trailer page on the website
    (`/watch/<app>/<number>`), which starts near 720p. In a check before
    the release, on a local copy of the site, a trailer played at 1280×720
    from 1.1 s, with sound;
  - the viewer shows the row's picture at once with a spinner, says plainly
    when a picture can't load or you're offline, and has the app's name,
    "n / N" and a strip of small pictures to jump to any other. The keyboard
    stays inside it;
  - pictures are never decoded bigger than they are, and the pictures kept
    in memory are capped at about 150 MB;
  - the pictures row is one Tab stop, and the arrow keys move along it.

## The website

What changed:

- **The look.** Flat surfaces in the app's own blue, Segoe UI Variable,
  8 px corners and thin borders. Gone: the blue and purple glows, cards that
  lift on hover, the numbered steps, pill badges, the big-number band, the
  closing banner, and the red heart button (Support is now a plain link).
  The header is a Store-like bar: the logo and name, a search box, and a few
  plain links (Packages, Guides, Windows app). The home page leaves the
  header's search box out, because it has its own big one.
- **A quiet home.** The heading (same words, so search engines still find
  it), the search box, your recent searches and links to the other tools.
  No charts and no app icons until someone searches; top apps are one click
  away behind "Show top apps".
- **Less work in the background.** The part of the site that keeps pages
  for offline use now fetches 11 files ahead instead of 23. Product pages
  fetch related apps only when you scroll to them.
- **The "Get DanStore for Windows" card.** A small card in the bottom-right
  corner that never blocks the page. It shows straight away on the first
  page load, only on Windows (or a desktop it can't tell), and never on the
  Windows page itself. On a product page it says "Open this app in
  DanStore"; if DanStore doesn't open, it offers "Didn't open? Get DanStore
  for Windows". "Not now" hides it for 30 days, Download for 90. If it's
  ignored, it comes back on at most 3 visits, then stays away for 30 days.
  The browser's own "Install DanStore" prompt no longer shows on Windows, so
  only one card is ever on screen.
- **The product page** in the Store's style: "Open in DanStore" as the main
  button, then Get packages and Share; trailers and screenshots (every one,
  not just 10), the description, "Install with winget", Additional
  information and "Report this app". The top of the page takes the app's
  colour when the Store gives one; plain white counts as none.
- **A feedback page,** `/feedback` (next section). The Contact page links to
  it, and the Privacy page says what a report contains and where it goes.

Requests on a first visit. "Before" was measured with a fresh browser at
1366×900; "after" was counted when the quiet home was finished.

| Page | Before | After |
|---|---|---|
| Home `/` | 52 requests: 24 for offline use, 2 app lists, 20 app images; 1,645 KB | 18 requests: no calls to the backend, no app icons |
| Contact | 30 requests: 24 for offline use; 1,547 KB | 18 requests |
| A product page | 50 requests: 24 for offline use, 2 app lists, 18 app images; 1,856 KB | 19 requests |

The amount downloaded after the change was not measured. The counts were
taken before the product page was restyled and trailers were added, and
were not taken again on the live site.

## Reports and suggestions

How it works for people:

- **In the app:**
  - **Report this app**, in the app page's "…" menu and under Additional
    information. You pick a reason ("It won't install", "The information is
    wrong", "It looks harmful or fake", "Something else") and write at least
    10 characters.
  - **Report this problem** on a failed download. It opens "Report this app"
    already filled in with the app, the error and "It won't install".
  - **Settings → Send feedback:** Report a problem, Suggest an app, Suggest
    an idea.
  - **Search with no results:** "Can't find it? Suggest this app", filled in
    with the words you searched for.
- **On the website:** the feedback page offers the same choices, and links
  such as "Report this app" fill it in.
- **What is sent is your choice.** "Include technical details" is off,
  except for a failed download, where you can untick it. "What will be sent"
  shows exactly what goes, and your Windows user name is removed first. An
  email address is optional, "only if you'd like a reply".
- **Each report becomes an issue** in the private GitHub repository
  `Riskraptor/danstore-feedback`, with a readable title and labels: the
  kind, the reason, and whether it came from the app or the website.
- **Repeats are grouped.** A report about the same app, with the same reason
  and error code as an open issue from the last 30 days, and a suggestion
  for an app already suggested, become a "Seen again" comment instead of a
  new issue. Ideas and "Report a problem" are never grouped.
- **Spam limits:** 5 reports from one internet address per hour, 20 per
  day, and 300 per day in all. A report that fails to send doesn't count.
- **Sent twice, filed once.** A double-click or a resend files one issue.
  The backend remembers each report's id; and because the free server
  forgets when it restarts, it also searches the list for that id before
  filing.
- **Nothing is lost.** If a report can't be delivered (no internet, GitHub
  down, the free server asleep), the app keeps it, says "We'll send it as
  soon as we can", and tries again at most once an hour for up to 14 days.
  It waits up to 70 s for an answer, because the free server can take a
  while to wake. The website offers to send the same text as a WhatsApp
  message instead. If a saved report is finally given up on, a message says
  so and points to the website's feedback page.
- **A self-check,** `/api/feedback/status`, says whether reports can be
  filed. The check after each deploy reads it.

Checked end to end on this PC today:

- **From the app** (Settings → Report a problem, "Include technical details"
  left off): "Thanks, your message is on its way" came 3.0 s after Send. It
  arrived as private issue #1, labelled `problem` and `from-app`. The body
  shows the kind, "Windows app 1.2.0", Windows 11 build 26300 x64, a report
  id and the message, and no personal details.
- **From the website** (`/feedback`, Report a problem): it sat on
  "Sending…" for about 5–9 s, then said "Thanks, your message is on its
  way." It arrived as issue #2, labelled `problem` and `from-web`, with the
  kind, "Website", a report id and the message.
- **Sending the website report again with the same report id** got a plain
  "ok" (`{"ok":true,"grouped":false}`): no new issue and no comment.
- Both test issues were closed as "not planned".

## Checked for the release

- **The release pull request, #73,** was merged on 11 December 2026 at
  10:09 UTC (`733d4c7`). Its checks passed: `test` 9 min 16 s, `windows`
  10 min 56 s, `verify` 6 min 10 s, `verify-backend` 51 s, and
  `probe-production`. The website host's own check (Vercel) fails on every
  pull request from this PC because it can't verify who made the commit;
  that is expected, not a code problem.
- **The three release runs on master** all succeeded: backend
  (48761014160), website (48761014137) and Windows (48761014228).
- **The update file.** The live `latest.json` says 1.2.0, and its signature
  checks out against the public half of the release key
  (`Desktop/installer/danstore-release-public.pem`).
- **The four downloads** match their published size and SHA-256:

  | File | Size (bytes) |
  |---|---|
  | `DanStore-1.2.0-x64-setup.exe` | 16,319,328 |
  | `DanStore-1.2.0-arm64-setup.exe` | 15,589,415 |
  | `DanStore-1.2.0-x64-portable.zip` | 22,042,272 |
  | `DanStore-1.2.0-arm64-portable.zip` | 20,609,354 |

- **The installers are not code-signed:** no certificate has been bought
  (see `docs/code-signing.md`). Updates are protected by the release key's
  signature and the SHA-256 checks.
- **The backend** answers `/health` with version 2.7.0, and the website
  answers.
- **A new step in the release** makes the website wait until the new
  backend is live before it is published, so 1.2.0's trailer button never
  points at a trailer page that isn't there yet.
- **The self-update on this PC.** The installed 1.1.0 showed "DanStore 1.2.0
  is available". Its Update button was pressed, and 1.2.0's window was on
  screen 19 s later. The installed version afterwards was 1.2.0+733d4c70.

Found and fixed in the release pull request (tests only; the app itself did
not change):

- On a Linux test machine running about 7 times slower than usual, the
  "Report this app" test timed out. Reviews and related apps arrived late
  and pushed the link out of sight, so the test's click met nothing. Tests
  now click a control only once it really is the thing under the pointer.
- A test that checks reports aren't cut short raced two timers on a busy
  machine. It now proves the same thing without the race.

### Found after the release (#74)

- **What:** on the live site, two addresses with an extra part after
  `/api/` got the website host's own "not found" page:
  `/api/feedback/status` (the reports self-check) and
  `/api/donate/supporters` (the Support page's totals and supporter list).
  `/api/donate`, `/api/feedback` and `/api/app/<id>` worked, so reports
  themselves were never affected. The supporters address was already broken
  before chapter 3.
- **Why:** the website's catch-all for the backend only matched one part
  after `/api/`.
- **Fix:** a rule now sends exactly those two addresses to the backend, with
  two routing tests. The check after each deploy now fails if either of
  them doesn't reach the backend, instead of only warning. The "Check it
  works" steps in `docs/feedback.md` were corrected: browsers are refused by
  design, so check with `curl` and a DanStore user agent.
- **Checks:** lint 0 errors, typecheck, 218 unit tests, build, and 374
  Playwright tests passed locally. Merged at 14:25 UTC (`f0b37f8`); the
  deploy (48802140560) succeeded and kept the live 1.2.0 release as it was.
- **Live afterwards:** `/api/feedback/status` answers `{"ready":true,"reason":"ok"}`,
  and `/api/donate/supporters` answers too.

## Found and fixed along the way

Every part was reviewed before it merged, then the whole app, site and
backend were read again for bugs, silent failures and unclear words. The
fixes that matter most to people:

**Reports**
- A repeat could be added to an issue that was already closed or more than
  30 days old. It now checks first, and opens a new issue instead.
- While GitHub was down, failed sends still counted against the spam limit,
  so people were told to wait. They no longer count.
- The "Thanks" after Send was hidden when notifications were turned off in
  Settings. It answers your own click, so it now always shows, and screen
  readers announce it.
- A notice could cover the Send button.
- A long log could make a report too big to send. The log is now trimmed
  from the front, so a report always fits.
- Saved reports were retried about every 2 hours instead of every hour.
- The 70 s wait for an answer never applied: reports shared the Store
  connection's 45 s limit and were cut short. They now have their own.
- A report the website refused for good was dropped without a word. Now the
  form stays open and points to the website's feedback page.
- Saved reports could be dropped while the website was being redeployed.
  Those answers now mean "try again later".
- Trimming the log could cut a line in half after the user name was
  removed.
- A failed install now opens "Report this app" with "It won't install"
  already chosen.
- On the website, a very long pasted message was cut short silently. It now
  says "Please keep your message under 4,000 characters" with a count.
  Before reports were set up, the page showed a technical message naming a
  server setting; it now says it in plain words. The Privacy page promised
  automatic deletion that nothing did; it now says reports stay in a private
  place only the team sees, and to ask through Contact to remove one.

**The app**
- `danstore://downloads/` with a slash at the end was an "unknown link".
- Telegram's white icon was hard to see on light tiles. Light icons now get
  a plate behind them.
- Pictures already on disk waited behind slow downloads, which undid fast
  Back on a slow connection.
- After Back, keyboard focus could be lost. It now lands on the page heading
  if its old place is gone.
- A press on a faint arrow in the picture viewer closed the viewer.
- Raw technical error text could reach people. It no longer does, and a
  plain-English check led to 26 wording fixes.
- **Charts.** The owner saw "Nothing in this chart right now" on Games ›
  Music › Best rated in 1.1.0. The Store had sent nothing back during a
  network drop, and DanStore took that for an empty chart. It now asks
  again, and if the Store still sends nothing it says "The Store didn't send
  this chart. Try again." A check of all 170 charts also found categories
  the Store lists but never fills, such as Games › Social and Video and
  Apps › Media. DanStore now checks categories in the background, hides the
  empty ones, and remembers the answer for 7 days. A second check after the
  fix confirmed those categories are empty at the Store's end, not in
  DanStore.
- The release notes first said app pages show "each app's own colours".
  Since the Store sends plain white for nearly every app, the line was
  corrected.

**The website**
- The header overlapped itself at 1024 px wide, an old "Better" badge was
  left behind, and the blue text in dark mode was too faint. Text now uses
  its own readable blue. Search result titles had no visible keyboard focus.
- "Open in DanStore" left people stuck if DanStore wasn't installed. The
  "Didn't open?" card fixes that.
- The app card waited 1 s before showing; it now shows at once.
- Pages kept for offline use could pile up without limit; old ones now
  expire. A browser that can't save settings got the card on every page; it
  now checks first.
- Closing the website's picture viewer started the first trailer playing,
  with sound.
- The site's security rules would have blocked the trailer player. They now
  allow just what it needs.
- Looking up trailers held up the first answer for a game's page by 3–4 s.

## Still open

- **PR #69** (1.1.1, a one-time offer to keep apps up to date) is still
  open. It was written before 1.2.0, so merging it as it is would lower the
  version. It needs the owner's decision.
- **The website's pictures of the Windows app.** The Windows page still
  shows its five pictures and comparison for DanStore 1.1.0, and one picture
  still shows Visual Studio Code as 1.113.0. They need taking again from the
  real 1.2.0 app; only then should the version the page names be raised to
  1.2.0.
- **Browser checks:** that the trailer button in the installed app opens a
  trailer page that plays; trailer playback in Safari and Firefox; and the
  product page's top panel on a 1366×768 screen, where it may be taller than
  the window.
- **A resent report after the backend restarts** was not tested live. Then
  the backend relies on searching the list for the report id, not on its
  memory.
- **The installers aren't code-signed** (no certificate bought).
- **App colours** rarely show on app pages, because the Store sends plain
  white for nearly every app.
- **Chapter 2's open items were not part of this chapter:** whole-bundle
  update sizes (209 MB for App Installer, where the Microsoft Store
  downloads 36 MB) and the myHP update.
- **Small things left for later:** after a broken picture is dropped from
  the row, keyboard focus goes to the page heading; going offline in the
  middle of a trailer on the website starts it again from the beginning;
  the viewer's strip of small pictures doesn't tell screen readers which
  one is showing; a page more than 2 steps forward is rebuilt (its scroll
  position is kept).
- **Started in the background,** DanStore 1.1.0 brought itself to the front
  about 1.9 s later. Whether 1.2.0 does the same was not checked.
- **Not measured today:** 1.1.0's pages inside the app; installs and
  "Update all"; the Microsoft Store; scrolling an app page; memory on this
  PC; and the website's request counts and download sizes on the live site.

## Screenshots

DanStore's window only, 1600×1025, all from today's run. "Before" is in
[`chapter-3/before/`](chapter-3/before/) and "after" in
[`chapter-3/after/`](chapter-3/after/).

| File | What it shows |
|---|---|
| [`before/01-home-update-notice.jpg`](chapter-3/before/01-home-update-notice.jpg) | 1.1.0 Home with the "DanStore 1.2.0 is available" notice and its Update button |
| [`before/02-app-page-netflix.jpg`](chapter-3/before/02-app-page-netflix.jpg) | 1.1.0 Netflix page: title and Get across the top, screenshots below |
| [`after/01-home-after-update.jpg`](chapter-3/after/01-home-after-update.jpg) | 1.2.0 Home right after the self-update |
| [`after/02-app-page-netflix.jpg`](chapter-3/after/02-app-page-netflix.jpg) | 1.2.0 Netflix page: the Microsoft Store layout, a card on the left (icon, name, rating, Get, share, more) beside screenshots and the description |
| [`after/03-app-page-spotify.jpg`](chapter-3/after/03-app-page-spotify.jpg) | 1.2.0 Spotify page, opened from a search suggestion; "This PC meets every requirement DanStore can check" |
| [`after/04-apps-charts.jpg`](chapter-3/after/04-apps-charts.jpg) | 1.2.0 Apps page: categories, chart tabs, Open/Update/Get on each tile |
| [`after/05-search-results.jpg`](chapter-3/after/05-search-results.jpg) | 1.2.0 results for "spotify", 40 shown, All/Apps/Games and Free only |
| [`after/06-report-sent.jpg`](chapter-3/after/06-report-sent.jpg) | Settings → Send feedback after sending the app's test report: "Thanks, your message is on its way." |
