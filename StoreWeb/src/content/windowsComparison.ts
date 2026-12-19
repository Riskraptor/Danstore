/**
 * DanStore and the Microsoft Store, side by side, on /windows: every number
 * and claim the page makes about the two stores lives here, so it can be
 * updated in one place.
 *
 * Source: docs/chapter-2-audit.md, "After: DanStore 1.1.0", measured on
 * 9 December 2026 on one PC (Windows 11 build 26300, x64, a home connection).
 * Both stores were timed back to back on the same line where the line was
 * slower that afternoon. Times run from the click or key press to the moment
 * named.
 *
 * Write only what was measured, and keep the rows DanStore loses.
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
  /** What the row measures: a time, unless it is a download size. */
  measures?: 'size';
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
  danStoreVersion: '1.1.0',
  /** ISO date of the measurements. */
  measuredOn: '2026-12-09',
  /** Shows a note that the numbers are from an older version. */
  awaitingNewMeasurements: false,
  /** How the numbers were taken, shown under the tables. */
  method:
    'Measured on one Windows 11 PC (x64) on a home connection, with both stores sharing the line the same way. Each time runs from the click to the moment named; where a store was timed more than once, each run is shown. Your times will depend on your PC and connection.',

  timings: [
    {
      id: 'search-ready',
      what: 'From opening the store to a search box you can use',
      microsoftStore: '2.1–2.5 s',
      danStore: '0.6–0.7 s',
      better: 'danstore',
      highlight: {
        value: '0.6–0.7 s',
        label: 'from opening the app to a search box you can type in',
        versus: 'The Microsoft Store took 2.1–2.5 s.',
      },
    },
    {
      id: 'apps-page',
      what: 'Opening the top apps page until every icon shows',
      microsoftStore: 'Most icons still blank at 8.5 s',
      danStore: '0.5 s',
      better: 'danstore',
    },
    {
      id: 'home-drawn',
      what: 'From opening the store to a fully drawn home page',
      microsoftStore: 'Not finished at 10–16 s',
      danStore: '1.1–1.3 s',
      better: 'danstore',
    },
    {
      id: 'suggestions',
      what: 'Suggestions while you type a search',
      microsoftStore: 'Recent searches at once, suggestions at 0.6 s, their icons still blank at 4 s',
      danStore: '0.6 s after the last key, with icons',
      better: null,
    },
    {
      id: 'search-results',
      what: 'Search results after pressing Enter',
      microsoftStore: 'Text at 2.4 s, pictures at 4.4–5.6 s',
      danStore: '0.2–1.0 s, icons at 1.8–3.5 s',
      better: 'danstore',
    },
    {
      id: 'first-byte',
      what: 'From clicking Install to the download starting (Microsoft To Do)',
      microsoftStore: '7.4 s; 18.6 s and 64.6 s in earlier runs',
      danStore: '0.26 s',
      better: 'danstore',
      highlight: {
        value: '0.26 s',
        label: 'from clicking Install to the download starting',
        versus: 'The Microsoft Store took 7.4 s on the same line, and up to 65 s.',
      },
    },
    {
      id: 'install-total',
      what: 'From clicking Install to Microsoft To Do being installed',
      microsoftStore: '107.3 s (87 MB) on the same line; 66.8 s and 84.8 s (92 MB) on a faster one',
      danStore: '24.5 s (28 MB)',
      better: 'danstore',
      highlight: {
        value: '24.5 s',
        label: 'to install Microsoft To Do, from the click to done',
        versus: 'The Microsoft Store took 107 s for the same app on the same line.',
      },
    },
    {
      id: 'update-all',
      what: 'From clicking “Update all” to the first download starting',
      microsoftStore: 'Still checking for updates at 60 s',
      danStore: '1.0 s',
      better: 'danstore',
    },
    {
      id: 'update-size',
      what: 'Download size of one update (App Installer 1.29 to 1.30)',
      microsoftStore: '36 MB',
      danStore: '209 MB',
      better: 'microsoft',
      measures: 'size',
    },
    {
      id: 'install-size',
      what: 'Download size of a new install (Microsoft To Do)',
      microsoftStore: '87 MB',
      danStore: '28 MB: only the parts this PC needs',
      better: 'danstore',
      measures: 'size',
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
      danStore: { has: 'yes', note: 'danstore install, update, check and repair' },
      microsoftStore: { has: 'partly', note: 'Only through winget, which covers part of the catalogue' },
    },
    {
      id: 'reorder',
      feature: 'Reorder the download queue',
      danStore: { has: 'yes', note: 'Move a waiting download to the top, up or down' },
      microsoftStore: { has: 'no' },
    },
    {
      id: 'version-choice',
      feature: 'Choose an app’s version or processor type',
      danStore: { has: 'no', label: 'Not yet' },
      microsoftStore: { has: 'no' },
    },
    {
      id: 'background',
      feature: 'Keeps downloading after you close the window, with Windows notifications',
      danStore: { has: 'yes', note: 'It stays in the tray until downloads finish, with progress on the taskbar' },
      microsoftStore: { has: 'yes' },
    },
    {
      id: 'store-links',
      feature: 'Opens Microsoft Store links from websites and other apps',
      danStore: { has: 'yes', note: 'Once you choose DanStore for them in Windows Settings' },
      microsoftStore: { has: 'yes' },
    },
    {
      id: 'auto-update',
      feature: 'Keeps your apps up to date while it is closed',
      danStore: { has: 'yes', note: 'At sign-in and once a day; an app you have open is updated another time' },
      microsoftStore: { has: 'yes' },
    },
    {
      id: 'categories',
      feature: 'Browse apps by category and games by genre',
      danStore: { has: 'yes' },
      microsoftStore: { has: 'yes' },
    },
    {
      id: 'reviews',
      feature: 'Ratings and reviews on each app’s page',
      danStore: { has: 'yes', note: 'Most helpful or newest first' },
      microsoftStore: { has: 'yes' },
    },
    {
      id: 'requirements',
      feature: 'Checks your PC against an app’s requirements before you install it',
      danStore: { has: 'yes' },
      microsoftStore: { has: 'yes' },
    },
    {
      id: 'screen-readers',
      feature: 'Screen readers can name every app in a list',
      danStore: { has: 'yes' },
      microsoftStore: { has: 'yes' },
    },
  ] satisfies FeatureRow[] as FeatureRow[],
};

/** The word after the result that is ahead on a row: a shorter time is faster, a download smaller. */
export const aheadWord = (row: TimingRow): 'faster' | 'smaller' => (row.measures === 'size' ? 'smaller' : 'faster');

/** The rows shown as headline numbers at the top of the page, in order. */
export const comparisonHighlights = () =>
  WINDOWS_COMPARISON.timings.flatMap((row) => (row.highlight ? [{ id: row.id, ...row.highlight }] : []));
