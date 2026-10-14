/**
 * Starting points for the search page. Every ID here was checked against
 * Microsoft's catalog; keep it that way when editing (a wrong ID sends people
 * to someone else's app).
 */
export const POPULAR_APPS: { id: string; title: string; publisher: string }[] = [
  { id: '9N0DX20HK701', title: 'Windows Terminal', publisher: 'Microsoft' },
  { id: '9NKSQGP7F2NH', title: 'WhatsApp', publisher: 'WhatsApp Inc.' },
  { id: 'XP9KHM4BK9FZ7Q', title: 'Visual Studio Code', publisher: 'Microsoft' },
  { id: '9NZTWSQNTD0S', title: 'Telegram Desktop', publisher: 'Telegram Messenger' },
  { id: '9NCBCSZSJRSB', title: 'Spotify', publisher: 'Spotify AB' },
  { id: '9WZDNCRFJ3TJ', title: 'Netflix', publisher: 'Netflix, Inc.' },
  { id: '9NCVDN91XZQP', title: 'Python 3.12', publisher: 'Python Software Foundation' },
  { id: '9PDXGNCFSCZV', title: 'Ubuntu (WSL)', publisher: 'Canonical' },
  { id: '9NBLGGH4NNS1', title: 'App Installer (winget)', publisher: 'Microsoft' },
  { id: '9MZ95KL8MR0L', title: 'Snipping Tool', publisher: 'Microsoft' },
  { id: '9PB2MZ1ZMB1S', title: 'iTunes', publisher: 'Apple Inc.' },
  { id: '9PF4KZ2VN4W9', title: 'TranslucentTB', publisher: 'Charles Milette' },
];

const RECENT_KEY = 'danstore:recent-searches';
const MAX_RECENT = 8;

/** Recent searches, newest first. Storage can be unavailable (private mode): then there are none. */
export const readRecentSearches = (): string[] => {
  try {
    const parsed = JSON.parse(localStorage.getItem(RECENT_KEY) ?? '[]');
    return Array.isArray(parsed) ? parsed.filter((q): q is string => typeof q === 'string').slice(0, MAX_RECENT) : [];
  } catch {
    return [];
  }
};

const writeRecent = (list: string[]) => {
  try {
    if (list.length === 0) localStorage.removeItem(RECENT_KEY);
    else localStorage.setItem(RECENT_KEY, JSON.stringify(list));
  } catch {
    // Not persisted; nothing else depends on it.
  }
};

/** Records a search, moving a repeat to the front (case-insensitively). */
export const rememberSearch = (query: string): string[] => {
  const q = query.trim().slice(0, 80);
  if (!q) return readRecentSearches();
  const next = [q, ...readRecentSearches().filter((r) => r.toLowerCase() !== q.toLowerCase())].slice(0, MAX_RECENT);
  writeRecent(next);
  return next;
};

export const forgetSearch = (query: string): string[] => {
  const next = readRecentSearches().filter((r) => r !== query);
  writeRecent(next);
  return next;
};

export const clearRecentSearches = (): string[] => {
  writeRecent([]);
  return [];
};
