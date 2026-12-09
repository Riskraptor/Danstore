/**
 * DanStore and the Microsoft Store, side by side, on /windows: every number
 * and claim the page makes about the two stores lives here, so it can be
 * updated in one place.
 *
 * Source: docs/chapter-2-audit.md, measured on 9 December 2026 on one PC
 * (Windows 11 build 26300, x64, a home connection that peaked at about
 * 3.5 MB/s). Times run from the click or key press to the moment named.
 *
 * ┌─ PLACEHOLDERS ───────────────────────────────────────────────────────┐
 * │ The DanStore column holds DanStore 1.0.0's results. After measuring   │
 * │ the new release the same way (same PC, same apps, same method):       │
 * │   1. set `danStoreVersion` and `measuredOn`;                          │
 * │   2. replace every value marked `1.0.0` below (timings, highlights,   │
 * │      and the features marked "re-check");                             │
 * │   3. set `awaitingNewMeasurements` to false, which removes the note   │
 * │      under the tables.                                                │
 * │ Write only what was measured. Keep the rows DanStore loses.           │
 * └───────────────────────────────────────────────────────────────────────┘
 */

/** Which store did better on a timed row, if it is a like-for-like race. */
export type Better = 'danstore' | 'microsoft' | null;

export interface TimingRow {
  id: string;
  /** What was timed, in plain words. */
  what: string;
  microsoftStore: string;
  danStore: string;
  better: Better;
  /** A headline version of this row for the strip at the top of the page. */
  highlight?: {
    /** DanStore's result, short: "1.5 s". */
    value: string;
    /** What the value measures, finishing the sentence "<value> …". */
    label: string;
    /** The Microsoft Store's result, as a sentence. */
    versus: string;
  };
}

export interface Support {
  has: 'yes' | 'no' | 'partly';
  /** Replaces the plain "Yes", "No" or "Partly", e.g. "Not yet". */
  label?: string;
  /** A short detail under the answer. */
  note?: string;
}

export interface FeatureRow {
  id: string;
  feature: string;
  danStore: Support;
  microsoftStore: Support;
}

export const WINDOWS_COMPARISON = {
  /** The DanStore version the numbers below belong to. */
  danStoreVersion: '1.0.0', // 1.0.0
  /** ISO date of the measurements. */
  measuredOn: '2026-12-09', // 1.0.0
  /** Shows a note that the numbers are from an older version. */
  awaitingNewMeasurements: true,
  /** How the numbers were taken, shown under the tables. */
  method:
    'Measured on one Windows 11 PC (x64) on a home connection of about 3.5 MB/s, with both stores sharing the line the same way. Each time runs from the click to the moment named; where a store was timed twice, both runs are shown. Your times will depend on your PC and connection.',

  timings: [
    {
      id: 'search-ready',
      what: 'From opening the store to a search box you can use',
      microsoftStore: '2.1–2.5 s',
      danStore: '1.2–1.8 s', // 1.0.0
      better: 'danstore',
      highlight: {
        value: '1.2–1.8 s', // 1.0.0
        label: 'from opening the app to a search box you can type in',
        versus: 'The Microsoft Store took 2.1–2.5 s.',
      },
    },
    {
      id: 'apps-page',
      what: 'Opening the top apps page until every icon shows',
      microsoftStore: 'Most icons still blank at 8.5 s',
      danStore: '1.5 s', // 1.0.0
      better: 'danstore',
      highlight: {
        value: '1.5 s', // 1.0.0
        label: 'to show the whole top apps page, icons and all',
        versus: 'The Microsoft Store still had most icons blank at 8.5 s.',
      },
    },
    {
      id: 'home-drawn',
      what: 'From opening the store to a fully drawn home page',
      microsoftStore: 'Not finished at 10–16 s',
      danStore: '6.7 s', // 1.0.0
      better: 'danstore',
    },
    {
      id: 'suggestions',
      what: 'Suggestions while you type a search',
      microsoftStore: '0.46 s after the last key',
      danStore: 'None: the search runs when you press Enter', // 1.0.0
      better: 'microsoft',
    },
    {
      id: 'search-results',
      what: 'Search results after pressing Enter',
      microsoftStore: 'Text at 2.4 s, pictures at 4.4–5.6 s',
      danStore: '0.24–2.2 s, icons at 4.1 s', // 1.0.0
      better: 'danstore',
    },
    {
      id: 'first-byte',
      what: 'From clicking Install to the download starting (Microsoft To Do)',
      microsoftStore: '18.6 s, and 64.6 s in a run that sat “Queued”',
      danStore: '13.7 s, and 28.9 s in a slow run', // 1.0.0
      better: 'danstore',
    },
    {
      id: 'install-total',
      what: 'From clicking Install to Microsoft To Do being installed',
      microsoftStore: '66.8 s and 84.8 s (92 MB)',
      danStore: '60.3 s and 62.1 s (87 MB)', // 1.0.0
      better: 'danstore',
      highlight: {
        value: '60–62 s', // 1.0.0
        label: 'to install Microsoft To Do, from the click to done',
        versus: 'The Microsoft Store took 67–85 s for the same app.',
      },
    },
    {
      id: 'update-all',
      what: 'From clicking “Update all” to the first download starting',
      microsoftStore: 'Still checking for updates at 60 s',
      danStore: '14.1 s', // 1.0.0
      better: 'danstore',
    },
    {
      id: 'update-size',
      what: 'Download size of one update (App Installer 1.29 to 1.30)',
      microsoftStore: '36 MB',
      danStore: '209 MB', // 1.0.0
      better: 'microsoft',
    },
  ] satisfies TimingRow[] as TimingRow[],

  features: [
    {
      id: 'speed',
      feature: 'Shows download speed and time left',
      danStore: { has: 'yes', note: 'For example “12.4 MB of 80 MB · 3.2 MB/s · 13 s left”' },
      microsoftStore: { has: 'no', note: 'Amount downloaded and percent only' },
    },
    {
      id: 'queue',
      feature: 'Choose how many downloads run at once, and set a speed limit',
      danStore: { has: 'yes' },
      microsoftStore: { has: 'no' },
    },
    {
      id: 'keep-files',
      feature: 'Keep an app’s installer files, to install it again offline or on another PC',
      danStore: { has: 'yes' },
      microsoftStore: { has: 'no' },
    },
    {
      id: 'command-line',
      feature: 'Install and update apps from the command line',
      danStore: { has: 'yes', note: 'DanStore install, update, check and repair' },
      microsoftStore: { has: 'partly', note: 'Only through winget, which covers part of the catalogue' },
    },
    {
      id: 'reorder',
      feature: 'Reorder the download queue',
      danStore: { has: 'no', label: 'Not yet' }, // re-check
      microsoftStore: { has: 'no' },
    },
    {
      id: 'version-choice',
      feature: 'Choose an app’s version or processor type',
      danStore: { has: 'no', label: 'Not yet' }, // re-check
      microsoftStore: { has: 'no' },
    },
    {
      id: 'background',
      feature: 'Keeps downloading after you close the window, with Windows notifications',
      danStore: { has: 'no', label: 'Not yet', note: 'Downloads pick up where they left off next time' }, // re-check
      microsoftStore: { has: 'yes' },
    },
    {
      id: 'screen-readers',
      feature: 'Screen readers can name every app in a list',
      danStore: { has: 'no', label: 'Not yet' }, // re-check
      microsoftStore: { has: 'yes' },
    },
  ] satisfies FeatureRow[] as FeatureRow[],
};

/** The rows shown as headline numbers at the top of the page, in order. */
export const comparisonHighlights = () =>
  WINDOWS_COMPARISON.timings.flatMap((row) => (row.highlight ? [{ id: row.id, ...row.highlight }] : []));
