import type { ReactNode } from 'react';
import { useTheme } from '@/contexts/ThemeContext';
import { cn } from '@/lib/utils';
import {
  PLACEHOLDER_SIZE,
  SCREENSHOTS,
  screenshotSrcSet,
  screenshotUrl,
  type ScreenshotFile,
  type ScreenshotSlot,
} from '@/content/windowsScreenshots';

/**
 * A Windows 11 window around a screenshot: 10px corners, a hairline edge and
 * the deep shadow of a window that has focus.
 */
export const WindowFrame = ({ children, className }: { children: ReactNode; className?: string }) => (
  <div
    className={cn(
      'overflow-hidden rounded-lg border border-border bg-card shadow-[0_2px_6px_rgb(0_0_0/0.06),0_24px_48px_-12px_rgb(0_0_0/0.22)] dark:shadow-[0_2px_6px_rgb(0_0_0/0.3),0_24px_48px_-12px_rgb(0_0_0/0.6)]',
      className,
    )}
  >
    {children}
  </div>
);

type PlaceholderLayout = 'home' | 'app-page' | 'list';

const LAYOUT: Record<ScreenshotSlot, PlaceholderLayout> = {
  'home-dark': 'home',
  'home-light': 'home',
  'app-page': 'app-page',
  'downloads-progress': 'list',
  updates: 'list',
};

const Bar = ({ className }: { className?: string }) => <span className={cn('block rounded-full bg-foreground/10', className)} />;

/**
 * Stands in for a screenshot that hasn't been taken yet: the outline of the
 * app's window (navigation rail, search box, cards) in quiet shapes, at the
 * same size the screenshot will have, so nothing moves when it arrives.
 * Deliberately abstract: it must never pass for the real app.
 */
const ScreenshotPlaceholder = ({ slot, label }: { slot: ScreenshotSlot; label: string }) => {
  const layout = LAYOUT[slot];
  return (
    <div
      role="img"
      aria-label={`Screenshot coming soon: ${label}`}
      className="relative flex bg-background"
      style={{ aspectRatio: `${PLACEHOLDER_SIZE.width} / ${PLACEHOLDER_SIZE.height}` }}
    >
      {/* Navigation rail */}
      <div className="flex w-[7%] flex-col items-center gap-[6%] border-r border-border/70 pt-[5%]" aria-hidden="true">
        {[0, 1, 2, 3, 4].map((i) => (
          <span key={i} className={cn('block aspect-square w-[42%] rounded-[22%]', i === (layout === 'list' ? 3 : 0) ? 'bg-primary/70' : 'bg-foreground/10')} />
        ))}
      </div>
      <div className="flex min-w-0 flex-1 flex-col" aria-hidden="true">
        {/* Title bar with the search box */}
        <div className="flex h-[9%] items-center justify-center border-b border-border/70">
          <span className="block h-[46%] w-[44%] rounded-full border border-border bg-control" />
        </div>
        <div className="flex flex-1 flex-col gap-[3.5%] p-[3.5%]">
          {layout === 'home' && (
            <>
              <span className="block h-[44%] rounded-[1.2%/2%] bg-gradient-to-br from-primary/35 via-primary/15 to-primary/5" />
              <Bar className="h-[3.5%] w-[28%]" />
              <div className="grid flex-1 grid-cols-4 gap-[2.5%]">
                {[0, 1, 2, 3].map((i) => (
                  <span key={i} className="block rounded-[6%/9%] border border-border bg-card" />
                ))}
              </div>
            </>
          )}
          {layout === 'app-page' && (
            <>
              <div className="flex h-[24%] items-center gap-[3%]">
                <span className="block aspect-square h-full rounded-[18%] bg-gradient-to-br from-primary/45 to-primary/15" />
                <div className="flex h-full flex-1 flex-col justify-center gap-[8%]">
                  <Bar className="h-[16%] w-[45%] bg-foreground/15" />
                  <Bar className="h-[11%] w-[28%]" />
                  <span className="block h-[22%] w-[16%] rounded-full bg-primary/70" />
                </div>
              </div>
              <div className="grid h-[38%] grid-cols-3 gap-[2.5%]">
                {[0, 1, 2].map((i) => (
                  <span key={i} className="block rounded-[4%/7%] border border-border bg-card" />
                ))}
              </div>
              <Bar className="h-[3%] w-[90%]" />
              <Bar className="h-[3%] w-[75%]" />
            </>
          )}
          {layout === 'list' &&
            [62, 38, 100, 100, 100].map((progress, i) => (
              <div key={i} className="flex flex-1 items-center gap-[2.5%] rounded-[1%/6%] border border-border bg-card px-[2.5%]">
                <span className="block aspect-square h-[52%] rounded-[22%] bg-foreground/10" />
                <div className="flex h-full flex-1 flex-col justify-center gap-[10%]">
                  <Bar className="h-[14%] w-[34%] bg-foreground/15" />
                  {slot === 'downloads-progress' && progress < 100 ? (
                    <span className="block h-[10%] w-full overflow-hidden rounded-full bg-foreground/10">
                      <span className="block h-full rounded-full bg-primary/80" style={{ width: `${progress}%` }} />
                    </span>
                  ) : (
                    <Bar className="h-[10%] w-[22%]" />
                  )}
                </div>
                <span className="block h-[38%] w-[12%] rounded-full bg-foreground/10" />
              </div>
            ))}
        </div>
      </div>
      <span className="absolute inset-0 flex items-center justify-center" aria-hidden="true">
        <span className="rounded-full border border-border bg-card px-3 py-1.5 text-xs font-medium text-muted-foreground shadow-flyout">
          Screenshot coming soon
        </span>
      </span>
    </div>
  );
};

interface ScreenshotProps {
  slot: ScreenshotSlot;
  /** What the screenshot shows, for screen readers (and the placeholder). */
  alt: string;
  /** The `sizes` attribute: how wide the picture is shown at each screen width. */
  sizes: string;
  /** The page's main picture: loaded first, never lazily. */
  priority?: boolean;
}

const imgProps = (slot: ScreenshotSlot, file: ScreenshotFile, { alt, sizes, priority }: Omit<ScreenshotProps, 'slot'>) => ({
  src: screenshotUrl(slot, file),
  srcSet: screenshotSrcSet(slot, file),
  sizes,
  width: file.width,
  height: file.height,
  alt,
  decoding: 'async' as const,
  loading: priority ? ('eager' as const) : ('lazy' as const),
  // Lower-case: React 18 passes it through to the attribute as it is.
  ...(priority ? { fetchpriority: 'high' } : {}),
  className: 'block h-auto w-full',
});

/** One screenshot slot: the picture when there is one, the placeholder until then. */
export const Screenshot = ({ slot, ...props }: ScreenshotProps) => {
  const file = SCREENSHOTS[slot];
  return file ? <img {...imgProps(slot, file, props)} /> : <ScreenshotPlaceholder slot={slot} label={props.alt} />;
};

/**
 * The app's home page in the theme the visitor sees the site in. With the
 * theme left to the system (and in the page rendered at build time) the
 * browser picks the matching picture itself.
 */
export const ThemedHomeScreenshot = ({ sizes, priority }: { sizes: string; priority?: boolean }) => {
  const { theme } = useTheme();
  const dark = SCREENSHOTS['home-dark'];
  const light = SCREENSHOTS['home-light'];
  // The same words whichever theme the browser picks.
  const alt = 'The DanStore for Windows home page, with a featured app, starter packs and must-have free apps';

  if (!dark || !light) {
    return <Screenshot slot={dark ? 'home-dark' : 'home-light'} alt={alt} sizes={sizes} priority={priority} />;
  }
  if (theme === 'dark') return <img {...imgProps('home-dark', dark, { alt, sizes, priority })} />;
  if (theme === 'light') return <img {...imgProps('home-light', light, { alt, sizes, priority })} />;
  return (
    <picture>
      <source media="(prefers-color-scheme: dark)" srcSet={screenshotSrcSet('home-dark', dark)} sizes={sizes} width={dark.width} height={dark.height} />
      <img {...imgProps('home-light', light, { alt, sizes, priority })} />
    </picture>
  );
};
