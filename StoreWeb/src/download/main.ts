// download.html: starts one file from Microsoft's servers in this tab. The
// navigation becomes a download (captured by the browser or a download
// manager) and this page stays, with a retry link and help. http files start
// through the sandboxed download frame, so Chrome asks about them instead of
// dropping them silently (see downloadFrame.ts).
import '@fontsource/ibm-plex-sans/400.css';
import '@fontsource/ibm-plex-sans/500.css';
import '@fontsource/ibm-plex-sans/600.css';
import '@fontsource/ibm-plex-mono/400.css';
import '../index.css';
import { isLinkExpired, readDownloadRequest } from '@/lib/downloadPage';
import { openViaDownloadFrame, prepareDownloadFrame } from '@/lib/downloadFrame';
import { formatBytes } from '@/lib/packages';

/** Time to paint this page before handing the tab to the download. */
const START_DELAY_MS = 300;

const applyTheme = () => {
  let theme: string | null = null;
  try {
    theme = localStorage.getItem('danstore-theme');
  } catch {
    // Storage unavailable: follow the system.
  }
  const dark = theme === 'dark' || (theme !== 'light' && window.matchMedia('(prefers-color-scheme: dark)').matches);
  document.documentElement.classList.add(dark ? 'dark' : 'light');
};

const show = (id: string) => document.getElementById(id)?.removeAttribute('hidden');

const startDownload = async (url: string) => {
  if (url.startsWith('http:') && (await openViaDownloadFrame(url))) return;
  window.location.assign(url);
};

applyTheme();

const request = readDownloadRequest(window.location.search);
if (!request) {
  show('invalid');
} else if (isLinkExpired(request.url)) {
  show('expired');
} else {
  const name = request.name ?? new URL(request.url).pathname.split('/').pop() ?? 'file';
  document.title = `Downloading ${name} | DanStore`;
  document.getElementById('file-name')!.textContent = name;
  if (request.size) document.getElementById('file-size')!.textContent = ` · ${formatBytes(request.size)}`;

  // A real link (long-press or right-click to save it), which a click
  // starts the same way as the first attempt.
  const again = document.getElementById('again') as HTMLAnchorElement;
  again.href = request.url;
  again.addEventListener('click', (e) => {
    if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    void startDownload(request.url);
  });

  const copy = document.getElementById('copy') as HTMLButtonElement;
  copy.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(request.url);
      copy.textContent = 'Link copied';
    } catch {
      window.prompt('Copy the download link:', request.url);
    }
  });

  show('starting');
  if (request.url.startsWith('http:')) void prepareDownloadFrame();
  window.setTimeout(() => void startDownload(request.url), START_DELAY_MS);
}
