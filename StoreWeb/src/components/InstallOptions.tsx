import { ExternalLink } from 'lucide-react';
import { CopyButton } from './CopyButton';
import { wingetCommand } from '@/lib/appSeo';
import { WINGET_HELP } from '@/lib/appFacts';

const onWindows = () => typeof navigator !== 'undefined' && /Windows/i.test(navigator.userAgent);

/**
 * Other ways to install an app: the winget command (works for MSIX and
 * Win32 Store apps alike) and, on Windows, a link that opens the app's
 * page in the Microsoft Store app.
 */
export const InstallOptions = ({
  productId,
  className = '',
  headingClassName = 'text-[0.9375rem] font-medium',
}: {
  productId: string;
  className?: string;
  /** The app page sets its section headings larger, as the Store does. */
  headingClassName?: string;
}) => {
  const command = wingetCommand(productId);
  return (
    <section aria-labelledby="install-heading" className={`fluent-card p-5 ${className}`}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id="install-heading" className={`${headingClassName} text-foreground`}>
          Install with winget
        </h2>
        {onWindows() && (
          <a
            href={`ms-windows-store://pdp/?ProductId=${encodeURIComponent(productId.toUpperCase())}`}
            className="flex items-center gap-1 text-[0.8125rem] font-medium text-primary-text hover:underline"
          >
            Open in Store app
            <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
          </a>
        )}
      </div>
      <div className="mt-3 flex items-center gap-2 rounded-md border border-border bg-muted/50 py-1.5 pl-3.5 pr-1.5">
        <span className="select-none font-mono text-[0.8125rem] text-muted-foreground" aria-hidden="true">
          &gt;
        </span>
        <code className="min-w-0 flex-1 overflow-x-auto whitespace-nowrap font-mono text-[0.8125rem] text-foreground" data-testid="winget-command">
          {command}
        </code>
        <CopyButton value={command} label="Copy winget command" />
      </div>
      <p className="mt-2.5 text-[0.8125rem] leading-relaxed text-muted-foreground">{WINGET_HELP}</p>
    </section>
  );
};
