# Chapter 4 audit: DanStore 1.2.1

Measured on 12 December 2026 on the project PC: Windows 11 build 26300, x64,
the same PC as chapters 2 and 3. The copy measured was the one installed in
`%LOCALAPPDATA%\Programs\DanStore`, with its everyday data folder. It was
1.2.0 (1.2.0+733d4c70) at first, then 1.2.1 (1.2.1+f135f2d8) once it had
updated itself. The checks ran between about 03:50 and 05:30 in the morning,
Kenya time, while nobody was using the PC.

DanStore 1.2.2, which fixes links to Microsoft 365 and Game Pass (below), is
in master but not released: GitHub stopped starting this repository's checks
and releases partway through (see "Still open").

## What chapter 4 set out to do

The owner sent a screenshot of the installed DanStore 1.2.0's Downloads page
and asked what was going on:

- **Claude's update had failed** with a long red message that began
  "Something unexpected stopped this…". In the owner's words, the error
  looked "funny" and "so lengthy".
- **Claude had no icon:** a grey square where its picture should be.
- **ChatGPT sat at "Paused, 0 B",** though nobody meant to pause it.

They then asked for **Settings** to stop being "all in one lengthy thing",
chose the **Windows 11 style** for it, and asked for anything related to be
found and fixed too. Finally they asked for the work to be done end to end,
through the release, without more questions.

So the goals were:

1. downloads that carry on after a dropped connection;
2. a Pause that only happens when someone means it;
3. failed lines that are one short headline, as in the Microsoft Store, with
   the rest behind **Details**;
4. icons that come back after a bad moment on the network;
5. Settings as a short home of cards, each leading to its own page, as in
   Windows 11;
6. anything related found on the way, then the release and a check on this
   PC.

Installs, the release key's signature and the SHA-256 checks were left
exactly as they were.

## How the numbers were taken

The same way as chapter 3, with `qdrive`, which is kept outside the repo. It
drives DanStore only through UI Automation, the interface screen readers
use, and never through the keyboard or mouse. It starts DanStore behind other
windows and captures only DanStore's own window, about 10 times a second.

One change since chapter 3: pressing a button such as Settings brings
DanStore to the front, and the tool used to stop as soon as that happened,
to stay out of the owner's way. Today it stopped only if someone used the
keyboard or mouse while DanStore was in front. Nobody did; the PC had been
idle for over 4 hours. On the first try, before that change, the tool
stopped and closed the owner's open DanStore 1.2.0. It closed cleanly, and
its download list was intact. DanStore was left open again at the end.

Each time is when the tool *saw* the event, so it can be up to about 0.1 s
late. "Settled" is the last frame that changed. Cold starts were run three
times on each version; other rows are single runs, so read them as signs,
not firm numbers. No tests were running during any timing.

Home keeps changing until about 9 s on every version. That is the banner
turning, so there is no "Home settled" row.

## Timing table

| What | DanStore 1.2.0 (chapter 3) | DanStore 1.2.0 (today) | DanStore 1.2.1 (today) |
|---|---|---|---|
| Cold start: window on screen | 0.68, 0.67 and 0.71 s | 0.95, 0.66 and 0.69 s | 0.68, 0.70 and 0.67 s |
| Cold start: first picture | 1.08, 1.12 and 1.09 s | 1.46, 1.08 and 1.10 s | 1.19, 1.13 and 1.16 s |
| Cold start: search box usable | 1.16, 1.20 and 1.17 s | 1.56, 1.15 and 1.18 s | 1.05, 1.21 and 1.25 s |
| Settings opened, settled | not measured | 0.33 and 0.22 s (the long page) | 0.32 s (the home of cards) |
| A Settings page opened from its card, settled | — | — (no pages) | 0.19–0.21 s, each of the 6 pages |
| Downloads page opened, settled | not measured | not measured | 0.19 s |
| Self-update: "Update DanStore now" pressed → the new version's window | 19 s (1.1.0 → 1.2.0) | **18.8 s** (1.2.0 → 1.2.1); 1.2.0 closed at 14.1 s | — |

How to read this:

- **Start-up is unchanged.** 1.2.1's window appears in 0.67–0.70 s, the same
  as 1.2.0 in chapter 3 and today. Today's first 1.2.0 start (0.95 s) was
  the first launch of the morning. A fourth 1.2.0 start, just before the
  update, took 1.28 s to the window, 1.78 s to the first picture and 1.89 s
  to a usable search box. The first picture is 0.03–0.05 s later on 1.2.1;
  that is within the tool's 0.1 s.
- **Settings is as quick to open, and each page is quicker to reach.** The
  home of cards settles in 0.32 s, like the old long page. Any page is then
  one press away and settles in about 0.2 s, where the old page needed
  scrolling.
- **The self-update took 18.8 s,** about the same as chapter 3's 19 s. Most
  of it is downloading and checking the new setup before 1.2.0 closes
  (14.1 s).
- **Not timed today:** installs and "Update all" (nothing was installed, to
  keep the owner's apps as they were), app pages, search and the Microsoft
  Store.

## What each part delivered

| Plan item | Pull request | Status |
|---|---|---|
| Downloads carry on after a dropped connection | #76 | done |
| A quick second click on Update or Resume no longer pauses it; a pause or cancel just before closing is kept | #76 | done |
| A failed download is one short line; Details shows the rest | #76 | done; checked in tests, not on this PC (nothing failed today) |
| About 70 messages in shorter, plainer words | #76 | done |
| Icons that didn't load are tried again | #76 | done |
| Settings like Windows 11: a home of cards, a page for each, Find a setting | #77 | done, and checked on this PC |
| DanStore 1.2.1 | #77 | released 12 December 2026 at 01:35 UTC |
| Links to Microsoft 365, Game Pass and other memberships (DanStore 1.2.2) | #78 | merged on 13 December 2026 without GitHub's checks; the release waits for GitHub (see "Still open") |
| A test that failed on CI by chance | #78 | fixed |

### What happened to the owner's three downloads

- **Claude's failed update.** A read timeout fired at the moment a read's
  bytes arrived. The connection was closed under the next read, which threw
  an error nothing expected, so the download failed as "something
  unexpected". That case now counts as a dropped connection: DanStore asks
  for the missing part again and carries on. On a shaky connection it also
  sends fewer repeat requests, waits a little longer between them, and the
  log says why a download was retried or paused.
- **Claude's grey icon.** The icon failed to load while the network was bad,
  and a picture that failed was never asked for again. Now a missing picture
  is asked for again when its page shows again and when DanStore is back
  online, up to three times. A picture the server says is gone is not asked
  for again.
- **ChatGPT "Paused, 0 B".** A Pause button takes the place of Update the
  moment Update is pressed, so a quick second click paused the download. A
  Pause within a second of the Update or Resume it replaced is now ignored,
  and the log notes it.

By this morning, Claude's update had gone through and its icon showed, and
ChatGPT was paused at 45.0 MB of 738 MB. ChatGPT stayed paused through the
self-update, as it should. It was not resumed, as that is the owner's choice.

### Short failed lines

A failed download is now one red headline, as in the Microsoft Store.
**Details** opens the rest: what to try, the error code and "Report this
problem". With Details open, the headline wraps so it can be read in full.
Notices, Windows notifications and the command line use the same headline.
Failures saved by 1.2.0 show in the new words.

### Settings like Windows 11

Settings opens on a short page: a DanStore card with the version and "Check
for updates", then six cards, each saying what is set right now: Appearance
and region ("Light theme · Kenya"), Installing ("Just for me"), Downloads
("16 connections · 1 at once · No speed limit"), Updates and notifications,
Troubleshooting and feedback, and About. Each card opens its own short page,
with "Settings > page" at the top. Back and Forward work as on every other
page. "Find a setting" lists matching settings as you type and takes you
straight to the row, highlighted for a moment.

## Checked for the release

- **Pull requests #76 and #77** were merged on 12 December 2026 at 00:50 and
  00:53 UTC (`a2af128`, `f135f2d`).
- **The release run, 48909096237,** failed the first time in the Linux
  interface tests: 30 tests timed out one after another, all waiting for
  windows to lay out (see "Still open"). The deploy step was skipped, so
  nothing half-released. The same code had passed on the pull requests, on
  the run's own Windows job and on this PC. Run again, it passed: `test`
  10 min 54 s, `windows` 11 min 46 s, `verify` 51 s, and `deploy`, finished
  at 01:35 UTC.
- **The update file.** The live `latest.json` says 1.2.1, and its signature
  checks out against the public half of the release key
  (`Desktop/installer/danstore-release-public.pem`).
- **The four downloads** match their published size and SHA-256:

  | File | Size (bytes) |
  |---|---|
  | `DanStore-1.2.1-x64-setup.exe` | 16,397,653 |
  | `DanStore-1.2.1-arm64-setup.exe` | 15,664,512 |
  | `DanStore-1.2.1-x64-portable.zip` | 22,166,374 |
  | `DanStore-1.2.1-arm64-portable.zip` | 20,721,999 |

- **The self-update on this PC.** Settings in the installed 1.2.0 showed
  "DanStore 1.2.1 is available" with the release notes. "Update DanStore
  now" was pressed, and 1.2.1's window was on screen 18.8 s later. The
  installed version afterwards was 1.2.1+f135f2d8.

## Found and fixed along the way

- **Links to memberships didn't open (fixed in 1.2.2, not yet released).**
  Checking the owner's screen this morning found that a link to Microsoft
  365 Personal, `https://danstore.kavangi.co.ke/product/CFQ7TTC0K5BF`,
  pasted into **Install**, got "That isn't a Store link or Product ID".
  Memberships such as Microsoft 365 and Game Pass have IDs of their own
  shape: `CFQ7TTC0` and four more characters. DanStore, the backend and the
  website knew only IDs starting with `9` or `XP`. So for a membership, the
  website's "Open in DanStore" button did nothing, the Install and search
  boxes turned the link away, and the website's own page came back as "App
  not found" until the browser filled it in. All five copies of the ID rule
  now accept the membership shape, and a sixth copy in the share preview was
  replaced by the site's own. DanStore already knew what to show once the
  page opened: "Get it in the Microsoft Store", with "This is a membership,
  so only the Microsoft Store can sign you up for it." A live check against
  the real Store confirmed Microsoft 365 Personal is a membership.
- **A test that failed by chance.** A Downloads layout test failed on the
  pull request's Linux run, and it was also among the 30 in the release
  run's first try. It waited to see one app installing while another waited
  its turn, and never saw it, for two reasons:
  - a pretend install is "Installing" for only 1.8 s, and one slow frame on
    a busy test machine hides it;
  - two apps added at the same moment take the single install slot in
    either order, so the second could install first.

  Both were reproduced on this PC by pausing the test for 2.5 s. The
  pretend install can now be held halfway until the test lets go, and the
  second app is added only once the first is seen installing. Eight other
  tests that waited for the same 1.8 s were fixed the same way. Two of
  them also checked words that are only true mid-install. The app itself
  didn't change. Either order is fine for two apps added at the same
  moment; DanStore keeps the page order for apps that are already waiting.
- **Earlier in the chapter** (in #76 and #77): an error code shown as
  "0×80004005" instead of "0x80004005"; the "Report this app" test clicking
  before a late section had moved the link; messages that pointed into the
  old long Settings page; and Windows' own settings now always named
  "Windows Settings > …".

## Still open

- **DanStore 1.2.2 is waiting for GitHub.** At 02:01 UTC GitHub stopped
  starting this repository's checks, with "The job was not started because
  recent account payments have failed or your spending limit needs to be
  increased". The repository is private, and December's included minutes are
  used up: GitHub's usage report puts December's Actions use at about $75 at
  list price, with $0 charged. Releases run on the same service, so 1.2.2
  can't be checked on CI or published until the limit is raised in GitHub's
  Billing settings or the minutes reset. On 13 December the owner chose to
  merge #69, #78 and this audit without GitHub's checks. The tests passed on
  this PC instead:
  - for master with #69 and #78 together, 925 core and 382 interface tests;
  - for #78, 28 backend ID tests;
  - for the website, lint, typecheck, 224 unit tests, the build and 374
    Playwright tests.

  Neither the website nor 1.2.2 goes out until GitHub runs jobs again.
  Then the last master run has to be started again, since a refused run
  doesn't retry by itself.
- **The release run's first-try failure.** 30 Linux interface tests timed
  out one after another, each waiting for a window to lay out, as if the
  shared test UI had stopped drawing. Tests that don't need drawing still
  passed. None of the earlier test logs kept on this PC shows anything like
  it, and the rerun passed. The cause was not found. Avalonia's own code was read for a switch that could stop
  drawing for all windows, and none was found.
- **PR #69, the one-time offer to keep apps up to date** for people who
  started on DanStore 1.0.0, was brought up to date with master. It now keeps
  master's version instead of lowering it to 1.1.1. It was merged just before
  #78, so it ships in 1.2.2, whose notes mention it.
- **The website's pictures of the Windows app** still show 1.1.0. They need
  taking again from the current app; only then should the version the page
  names be raised.
- **The installers aren't code-signed** (no certificate bought).
- **Not checked on this PC today:** a real failed download (nothing failed);
  installs and "Update all"; app pages and search; and DanStore 1.2.2.

## Screenshots

DanStore's window only, 1600×1025, all from today's run. "Before" is in
[`chapter-4/before/`](chapter-4/before/) and "after" in
[`chapter-4/after/`](chapter-4/after/).

| File | What it shows |
|---|---|
| [`before/01-downloads.jpg`](chapter-4/before/01-downloads.jpg) | 1.2.0 Downloads: ChatGPT paused at 45.0 MB of 738 MB, Claude updated with its icon, and "That isn't a Store link or Product ID" for the Microsoft 365 Personal link |
| [`before/02-settings.jpg`](chapter-4/before/02-settings.jpg) | 1.2.0 Settings: one long page, starting with Appearance and Installing, with Downloads and more further down |
| [`after/01-home-after-update.jpg`](chapter-4/after/01-home-after-update.jpg) | 1.2.1 Home right after the self-update |
| [`after/02-settings-home.jpg`](chapter-4/after/02-settings-home.jpg) | 1.2.1 Settings: the DanStore card and six cards, each with what is set now |
| [`after/03-settings-appearance.jpg`](chapter-4/after/03-settings-appearance.jpg) | Settings > Appearance and region |
| [`after/04-settings-installing.jpg`](chapter-4/after/04-settings-installing.jpg) | Settings > Installing |
| [`after/05-settings-downloads.jpg`](chapter-4/after/05-settings-downloads.jpg) | Settings > Downloads: connections, downloads at once, speed limit, metered connections, running in the background |
| [`after/06-settings-updates.jpg`](chapter-4/after/06-settings-updates.jpg) | Settings > Updates and notifications |
| [`after/07-settings-troubleshooting.jpg`](chapter-4/after/07-settings-troubleshooting.jpg) | Settings > Troubleshooting and feedback: Check this PC, Image cache, Send feedback |
| [`after/08-settings-about.jpg`](chapter-4/after/08-settings-about.jpg) | Settings > About |
| [`after/09-downloads.jpg`](chapter-4/after/09-downloads.jpg) | 1.2.1 Downloads after the update: ChatGPT still paused where it was, Claude with its icon |
