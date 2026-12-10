# Chapter 3 design: a Store-grade app page, smoother moves, reports and suggestions, and a calmer website

Date: 10 December 2026. Starting point: master at `1c859b5` (DanStore 1.1.0).
PR #69 (1.1.1, the one-time automatic-updates offer) is open and green; this
work ships after it as **DanStore 1.2.0**.

## Why

The owner wants DanStore to be clearly better than the Microsoft Store, not
just as good, and two things hold it back:

- **The website.** Visitors say it looks "funny" and AI-made. It also does a
  lot on every visit: two app charts, about 20 icons, and a service worker
  that quietly downloads 23 files (884 KB) in the background. Most visitors
  came to search for one app, so none of that is needed until they search.
  Existing website users also don't learn that the Windows app exists.
  Measured today (fresh browser, 1366×900):

  | Page | Requests | From the service worker | App lists | App images | Downloaded |
  |---|---|---|---|---|---|
  | Home `/` | 52 | 24 | 2 | 20 | 1,645 KB |
  | Contact | 30 | 24 | 0 | 0 | 1,547 KB |
  | A product page | 50 | 24 | 2 | 18 | 1,856 KB |
- **The app.** The app page has most of the Store's content but not its
  look. Moving between pages is rough: every page is rebuilt from scratch,
  Back forgets where you had scrolled to, and there's no Forward.
- **Feedback.** There is no way for anyone to report a broken install, a
  scam listing or a bug, or to suggest an app or an idea. The owner hears
  nothing unless people message them on WhatsApp.

Success: someone switching from the Microsoft Store finds the app page
familiar and the app quicker; a website visitor sees a clean, Store-like
page that loads almost nothing until they search, and learns about the app
at once; every report and suggestion reaches the owner as a tidy list they
can work through.

## Goals

1. **App page like the Microsoft Store's**, with everything DanStore
   already shows plus what the Store has and DanStore lacks.
2. **Smooth navigation in the app:** Back is instant and keeps your place;
   Forward exists; page changes animate like Windows 11; nothing stutters
   while scrolling an app page.
3. **Report and suggest**, in the app and on the website, landing as issues
   in a private GitHub repository.
4. **Website in the app's own Microsoft Store style**, with no app lists or
   icons fetched until the visitor searches, far fewer requests on a first
   visit, and an early "Get DanStore for Windows" popup.
5. **A deep bug sweep** of the app and the site, fixing what it finds.

## Non-goals

- No accounts or sign-in, on the site or in the app. Reports are anonymous
  unless the person adds an email address.
- No public status page for reports. The repository is private.
- No writing reviews or rating apps; DanStore keeps showing the Store's
  ratings and reviews, read-only.
- No change to how installs, updates, signatures or SHA-256 checks work.
- No new paid service. Everything runs on what exists today (Vercel, the
  Render backend, GitHub).

## Anti-goals (failure even if it "works")

- A popup that blocks the page, nags on every visit, or shows on phones
  where the Windows app is no use.
- A report form that can flood the owner's inbox with spam, or that sends
  the user's log or email without them seeing and choosing it.
- A redesign that loses the site's search ranking (its main title text and
  canonical links stay), breaks deep links, or slows the first paint.
- A smoother app that uses noticeably more memory or CPU at rest.
- Jargon anywhere in the UI. All text is plain, friendly English.

## Constraints

- Every rule from earlier chapters holds: build and verify on this PC with
  before-and-after screenshots and timings; `dotnet test Desktop/DanStore.sln`
  passes and new logic gets tests; the site passes lint, typecheck, unit
  tests, build and its Playwright specs; small PRs; CI green, with the
  Windows job as the real proof; few pushes (limited Actions minutes);
  nothing skipped or disabled to get green; ask before merging to master.
- The signing key, signature checks and SHA-256 checks are untouched.
- The owner is using this PC. No mouse or keyboard automation without
  asking first; window captures only with PrintWindow on DanStore's own
  window.
- The backend runs on Render's free plan: one instance, a disk that is wiped
  on each deploy, and no database. Anything that must persist goes to GitHub.
- Tests that assert the old home page (charts on `/`) are changed to assert
  the new behaviour, never skipped.

## Approaches considered

### Where reports go (decided by the owner: private GitHub issues)

| Option | Trade-off |
|---|---|
| **Private GitHub issues (chosen)** | Free, an email per report, labels and search, replies and closing. Needs one access token that only the owner can create. |
| Prefilled WhatsApp message | No setup, but every person must press send, and the owner gets loose messages instead of a list. |
| A database plus an inbox page on the site | The most control, but a new account and service to run, and an admin page to build and protect. |

### Which server talks to GitHub (builder-level choice, made here)

| Option | Trade-off |
|---|---|
| **The existing backend (StoreAPI on Render) (chosen)** | A single instance, so a strict per-address limit really holds. It already has rate limiting, client-address handling and .NET tests. The website proxy already forwards `/api/*` to it. |
| A new Vercel function | No cold start, but Vercel runs many short-lived copies, so a per-address limit can't be enforced without a store. That's the spam risk listed in the anti-goals. |

### App page shape

| Option | Trade-off |
|---|---|
| **The Store's two-pane page (chosen)** | On wide windows, a left panel with icon, name, publisher, rating and the Get button stays put while the right side scrolls. This matches the Microsoft Store's current product page, and the Get button is never out of reach. On narrow windows it falls back to one column, with a slim bar holding the Get button that slides in once the header scrolls away. |
| Keep today's layout and add the missing pieces | Less work, but it still doesn't look like the Store, which is what the owner asked for. |

## The design

### 1. Feedback pipeline (backend)

- **New endpoint** `POST /api/feedback` in StoreAPI, taking JSON:
  - `kind`: one of `app-report`, `problem`, `app-suggestion`, `idea`.
  - `reason` (for app reports): one of
    - `wont-install`: won't install or won't open;
    - `wrong-info`: wrong or misleading details;
    - `harmful`: harmful, a scam, or offensive;
    - `other`: something else.
  - `productId`, `appName`, `message` (required, 10–4,000 characters), and
    `contact` (optional, up to 200 characters).
  - `source`: `web` or `app`.
  - `appVersion`, `windowsVersion`, `errorCode` and `errorText`, for reports
    from the app.
  - `log`: up to 64 KB, sent only when the person ticked "Include DanStore's
    log".
  - A hidden honeypot field.
- **Issues** go to the repository named by `DANSTORE_FEEDBACK_REPO`, using
  the token in `DANSTORE_FEEDBACK_TOKEN`. Both are environment variables on
  Render.
  - The token is a fine-grained token that reaches **only** that repository,
    with Issues read-and-write.
  - Titles are readable:
    - "Report: WhatsApp (9NKSQGP7F2NH) won't install, 0x80073CFD"
    - "Suggest an app: Notion"
    - "Idea: dark mode schedule"
  - Labels: the kind, the reason, `from-app` or `from-web`.
  - The body is a short table of the details. The log goes in a folded
    block, and the email address goes on a line of its own.
- **Repeats are grouped**, but only where a repeat means the same thing
  (my call):
  - App reports with the same product, reason and error code as an open
    issue from the last 30 days.
  - App suggestions with the same app name (compared without case or
    spacing), so the most-wanted apps rise to the top.

  The repeat becomes a comment on the open issue ("Seen again: 4 times"),
  not a new issue. Ideas and "Report a problem" from Settings are never
  grouped, because two of them rarely say the same thing.
- **Spam limits**, held in memory on the single instance:
  - 5 per address per hour and 20 per day;
  - 300 in total per day;
  - messages that are too short or too long are refused.
  - On a refusal the reply says, in plain words, when to try again.
- **When it can't deliver, nothing is lost** (my call). This covers no
  token yet, a token GitHub refuses, GitHub being down, or the backend being
  asleep. The endpoint says which in a short code.
  - The app keeps the report, tries again later (at most once an hour, for
    up to 14 days), and says "We'll send it as soon as we can".
  - The website offers to send the same text as a prefilled WhatsApp
    message instead.
- **A self-check.** `GET /api/feedback/status` reports whether the token
  can reach the repository and add labels. The status contains no secrets.
  The deploy's smoke test reads it and warns, without failing, when it
  isn't ready. 1.2.0 does not wait for the token.
- The **website proxy** lets the desktop app reach this one endpoint. The app
  sends no browser Origin; it identifies itself by its user agent. Every
  other endpoint keeps today's same-site rule.
- Backend version: ApiVersion 2.7.0. Tests in StoreAPI.Tests use a fake
  GitHub handler (validation, limits, grouping, not set up).
- **Owner setup** (the builder writes the steps into `docs/feedback.md`):
  1. Create the private repo `Riskraptor/danstore-feedback`. The builder may
     do this with `gh`.
  2. Create a fine-grained token for that repo only. The owner does this
     step.
  3. Add both values on Render. The owner does this step.

### 2. App: Microsoft Store style app page

On wide windows (about 1,100 px and up), the page has two panes.

- **The left panel** (about 320 px) stays put. Top to bottom:
  - the icon and the app's name;
  - the publisher, as a link to their other apps;
  - the rating, with the count;
  - the big Get / Open / Update button with its "…" menu, and the install
    progress while it runs;
  - the age rating, the offer chips, and the one-line safety note.

  Its background is tinted with the app's own colour
  (`BackgroundColor`/PdpBackgroundColor, already downloaded and unused).
  `Contrast.cs` keeps the text readable on it. Apps without a colour get
  today's blurred artwork, which is blurred **once** when the image loads
  instead of a live blur effect inside the scrolling content.
- **The right side** scrolls, in this order:
  1. The gallery: trailers first, then screenshots, in one row, the way the
     Store does it.
  2. The short description (`ShortDescription`, unused today) as a lead.
  3. The description, folded.
  4. What's new and Features.
  5. System requirements, as now, checked against this PC.
  6. Ratings and reviews, as now.
  7. **People also like.** Use the Store's related-products data if the
     builder finds a reliable endpoint; otherwise use the top apps in this
     app's category, leaving out this app.
  8. **Additional information**, in the Store's three-column grid:
     - published by, developed by, release date, approximate size;
     - category, works on, languages;
     - publisher links: website, support, privacy policy;
     - additional terms: the license terms and copyright, which need
       `AdditionalLicenseTerms` and `PublisherCopyrightInformation` parsed;
     - permissions ("This app can"), age rating, warnings;
     - **Report this app**.
- **On narrow windows** the page is one column. A slim bar (icon, name, Get
  button or progress) slides in at the top once the header has scrolled away.
- **New actions:**
  - **Share** copies the website link to the app
    (`danstore.kavangi.co.ke/product/<id>`). That page works for people
    without DanStore and offers "Open in DanStore".
  - **Report this app**, in the "…" menu and under Additional information.
- Named elements used by tests stay (e.g. `PrimaryButton`).

### 3. App: smooth navigation

- **Back keeps the page alive.** The last pages in the back stack keep their
  built views, so Back shows the same view, scroll position, open sections and
  loaded images at once. The builder decides how many are kept, measuring
  memory. Pages that fall out of that cache still get their scroll position
  restored.
- **Forward:** Alt+Right and the mouse's forward button. No forward button
  on screen; the Store has none either.
- **Windows 11 style transitions:**
  - moving forward, the new page rises about 24 px and fades in over about
    250 ms, easing out;
  - going Back, a quick fade;
  - nothing when Windows' animations are off (`Motion.cs`).
- Smaller fixes that stop stutter:
  - the description is measured only when its width really changes;
  - screenshot and trailer rows are not rebuilt on unrelated updates;
  - the blur is done once (above).
- **Measured** before and after on this PC: app page open, Back to the
  previous page, and scrolling an app page.

### 4. App: report and suggest

- **Report this app** (app page): a dialog asks for
  - a reason (the four above) and a message, both required;
  - "Include DanStore's log", off by default, which can show the log before
    sending;
  - an email address, optional, "only if you'd like a reply".
- **Report this problem** on a failed download: opens the same dialog
  filled in with the app, the error code and the message, and the log box
  ticked. The person can untick it.
- **Settings → Send feedback:** Report a problem, Suggest an app, Suggest an
  idea.
- **Search with no results:** "Can't find it? Suggest this app", filled in
  with the search words.
- **No internet:** the report is saved and sent once the internet is back,
  and a notice confirms it. Reports that are sent are deleted.
- A `FeedbackClient` and a saved queue in DanStore.Core, with tests.

### 5. Website: the app's Microsoft Store style, loading almost nothing

- **Look.**
  - Flat Fluent surfaces with the app's own colours (accent #0D5CD3 /
    #4C9AFF), 8 px corners and hairline borders.
  - Segoe UI Variable, Fluent's type sizes, normal letter spacing.
  - Removed:
    - the blue and purple glows;
    - cards that lift on hover;
    - the numbered "how it works" steps;
    - pill badges and the big-number stats band;
    - the closing call-to-action band;
    - the red heart button (Support becomes a plain header link);
    - marketing phrasing, rewritten plainly.
  - The header becomes a Store-like bar: logo and name, a centred search
    box, a few plain links.
- **Home** is search-first: the heading (its SEO wording kept), the search
  box, recent searches (from the browser) and plain links to the other tools.
  It shows **no charts and no app icons** until someone searches. Top apps
  are one click away behind a "Show top apps" button, fetched only then.
- **Fewer requests on a first visit.**
  - The service worker precaches only the app shell, not all 23 files;
    other pages are cached when visited.
  - Product pages load "related apps" only when that section scrolls into
    view.
  - Target: a first visit to `/` makes no `/api` calls and loads no app
    icons. The builder records the request count before and after.
- **App popup.** It appears on the first page load, after the page is
  interactive, with no delay. It shows only to visitors on Windows (or an
  unknown desktop), and never on `/windows`.
  - It is a small card in the bottom-right corner that doesn't block
    anything.
  - The text is "Get DanStore for Windows. Install Store apps in one click,
    no sign-in", with Download and Not now.
  - On product pages it says "Open in DanStore", linking to
    `danstore://app/<id>`, and keeps a smaller "Don't have it? Get DanStore"
    link.
  - How often it shows (my call):
    - Not now hides it for 30 days.
    - Download (or Open in DanStore) hides it for 90 days.
    - If it's ignored, it comes back on the next visit, but on at most 3
      visits in all. After that it stays away until 30 days have passed.
    - One rule covers both versions of the card.
  - **The browser's own "Install DanStore" prompt** (`InstallPrompt.tsx`)
    sits in the same corner. On Windows it no longer shows, because the
    real app is the better offer there. Elsewhere (phones, Mac, Linux) it
    keeps working as now. Only one card is ever on screen.
  - It never renders during prerender, so hydration matches.
  - Playwright specs that click around `/` dismiss it in their setup; one
    spec covers the popup itself.
- **Product page** in the Store's style:
  - a hero tinted with the app's colour, the icon, name, publisher and
    rating;
  - **Open in DanStore** as the main button, then Get packages and Share;
  - then screenshots, the description, "Install with winget", Additional
    information, and **Report this app**.
- **Feedback page** `/feedback` with three choices: report a problem,
  suggest an app, suggest an idea. It is prefilled from links (for example
  `/feedback?type=app&id=<id>`), posts to `/api/feedback`, and says thanks.
  The Contact page links to it. The Privacy page says what a report contains
  and where it goes.

### 6. Deep bug sweep

- Already found:
  - `danstore://downloads/` (with a trailing slash) is an "unknown link";
  - the site's downloads screenshot shows "1.113.0";
  - Telegram's white icon is hard to see on light starter-pack tiles.
- Then reviewer agents read the app and the site for:
  - silent failures;
  - text that isn't plain English;
  - broken states (offline, empty, errors);
  - anything that freezes the window.
- Every confirmed finding is fixed with a test, or listed for the owner if it
  needs their decision.

## Delivery

An integration branch `chapter-3` from master. Small PRs go into it, each
green:

1. backend feedback endpoint;
2. website restyle, quiet home and popup;
3. website product page and feedback page;
4. app page;
5. navigation;
6. report and suggest in the app;
7. bug sweep fixes, then 1.2.0 version and release notes.

Then one PR from `chapter-3` to master, merged only with the owner's yes. It
publishes the site, the backend and 1.2.0. If #69 merges first, master is
merged into `chapter-3`.

**Checks per PR** (my call, as in chapter 2):
- Only `desktop.yml` runs on PRs into `chapter-3`, so the app PRs get it, and
  its Windows job is the proof.
- The website and backend PRs are checked locally before they merge into
  `chapter-3`: lint, typecheck, unit tests, build, the full Playwright suite
  and StoreAPI.Tests.
- The final PR to master runs everything in CI (`deploy-staging.yml`
  included), and that is the green that matters for the site and backend.
  No workflow triggers change, which saves Actions minutes.

**Proving reports live:**
- Before the final merge, the backend runs locally on this PC against the
  real repository. This needs the owner to have made the token. The token
  stays in an environment variable the owner sets; it is never printed or
  committed.
- After the merge, one test report is sent from the website and one from
  the app. Both are confirmed as issues and then closed.

## Left to the builder

- The exact Store endpoint for "People also like", with the category
  fallback.
- How many built pages Back keeps, chosen by measuring memory.
- Exact sizes, spacing and colours within the Fluent style.
- How the proxy recognises the desktop app for `/api/feedback`.
- Wording of every message, within plain, friendly English.
