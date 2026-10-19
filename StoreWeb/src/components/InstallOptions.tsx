import { ExternalLink, Terminal } from 'lucide-react';
import { CopyButton } from './CopyButton';
import { wingetCommand } from '@/lib/appSeo';

const onWindows = () => typeof navigator !== 'undefined' && /Windows/i.test(navigator.userAgent);

/**
 * Other ways to install an app: the winget command (works for MSIX and
 * Win32 Store apps alike) and, on Windows, a link that opens the app's
 * page in the Microsoft Store app.
 */
export const InstallOptions = ({ productId, className = '' }: { productId: string; className?: string }) => {
  const command = wingetCommand(productId);
  return (
    <section aria-labelledby="install-heading" className={`rounded-xl border border-border bg-card p-4 ${className}`}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h4 id="install-heading" className="flex items-center gap-2 text-sm font-semibold">
          <Terminal className="h-4 w-4 text-primary" aria-hidden="true" />
          Install with winget
        </h4>
        {onWindows() && (
          <a
            href={`ms-windows-store://pdp/?ProductId=${encodeURIComponent(productId.toUpperCase())}`}
            className="flex items-center gap-1 text-xs font-medium text-primary hover:underline"
          >
            <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
            Open in Store app
          </a>
        )}
      </div>
      <div className="mt-3 flex items-center gap-2 rounded-lg border border-border bg-muted/40 py-1.5 pl-3 pr-1.5">
        <code className="min-w-0 flex-1 overflow-x-auto whitespace-nowrap font-mono text-xs" data-testid="winget-command">
          {command}
        </code>
        <CopyButton value={command} label="Copy winget command" />
      </div>
      <p className="mt-2 text-[11px] leading-snug text-muted-foreground">
        Paste into Terminal or PowerShell on Windows 10 or 11. winget installs the app from the Microsoft Store and keeps it
        updated.
      </p>
    </section>
  );
};
