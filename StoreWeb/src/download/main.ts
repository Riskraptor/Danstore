// download.html: starts one file from Microsoft's servers in this tab. The
// navigation becomes a download (captured by the browser or a download
// manager) and this page stays, with a retry link and help.
import '@fontsource/ibm-plex-sans/400.css';
import '@fontsource/ibm-plex-sans/500.css';
import '@fontsource/ibm-plex-sans/600.css';
import '@fontsource/ibm-plex-mono/400.css';
import '../index.css';
import { isLinkExpired, readDownloadRequest } from '@/lib/downloadPage';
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

  const again = document.getElementById('again') as HTMLAnchorElement;
  again.href = request.url;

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
  window.setTimeout(() => window.location.assign(request.url), START_DELAY_MS);
}
