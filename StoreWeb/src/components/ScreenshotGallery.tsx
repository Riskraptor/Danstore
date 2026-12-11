import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import * as DialogPrimitive from '@radix-ui/react-dialog';
import { ChevronLeft, ChevronRight, Loader2, Play, X } from 'lucide-react';
import { StoreImage } from './StoreImage';
import { TrailerPlayer } from './TrailerPlayer';
import { sizedImageUrl } from '@/lib/safeUrl';
import { trailerLabel } from '@/lib/trailers.js';
import { cn } from '@/lib/utils';

export interface Shot {
  src: string;
  width?: number;
  height?: number;
}

/** A trailer as the row shows it: its picture, and the playlist the viewer plays. */
export interface GalleryTrailer {
  image: string;
  hls: string;
  width?: number;
  height?: number;
}

interface ScreenshotGalleryProps {
  shots: Shot[];
  /** Shown first, numbered as the backend and the Windows app number them. */
  trailers?: GalleryTrailer[];
  /** The app's name, for alt text and the viewer's title. */
  title: string;
}

/**
 * One item of the row and the viewer. `n` of `count` numbers it among its
 * own kind: "Trailer 2 of 2", "Screenshot 1 of 3".
 */
interface Item {
  key: string;
  kind: 'trailer' | 'screenshot';
  /** The picture: a screenshot, or a trailer's still. */
  src: string;
  width?: number;
  height?: number;
  hls?: string;
  n: number;
  count: number;
}

/** A horizontal swipe longer than this (px) moves to the next or previous item. */
const SWIPE_PX = 50;

const ratioOf = (item: { width?: number; height?: number }) => (item.width && item.height ? item.width / item.height : undefined);

/** Width to ask the image service for in the viewer: about the screen's width in device pixels. */
const viewerWidth = () => {
  const px = Math.round((window.innerWidth || 1280) * (window.devicePixelRatio || 1));
  return px <= 960 ? 960 : px <= 1440 ? 1440 : 1920;
};

/** "Play trailer 1 of 2: Halo Infinite" ("Play trailer: Halo Infinite" for an app's only one). */
const playLabel = (item: Item, title: string) => `Play ${trailerLabel(item.n, item.count).toLowerCase()}: ${title}`;

/** The video's own controls use the arrow keys and drags (seeking); the viewer leaves those to it. */
const isVideo = (target: EventTarget | null) => target instanceof HTMLVideoElement;

/**
 * Closes the viewer with the browser's Back button (or a phone's back
 * gesture) instead of leaving the app page. Opening adds a history entry
 * for the same address; closing any other way removes it again.
 */
const useBackToClose = (open: boolean, onClose: () => void) => {
  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  useEffect(() => {
    if (!open) return;
    // Keep the router's own state so it sees the same page when we return.
    window.history.pushState({ ...window.history.state, danstoreViewer: true }, '');
    const onPop = () => {
      // Still on one of our entries (e.g. a duplicate from a double effect run).
      if (window.history.state?.danstoreViewer) return;
      closeRef.current();
    };
    window.addEventListener('popstate', onPop);
    return () => {
      window.removeEventListener('popstate', onPop);
      // Closed with the X, Escape or a tap: drop the entry we added, but
      // only while it is still the current one (never undo a navigation).
      if (window.history.state?.danstoreViewer) window.history.back();
    };
  }, [open]);
};

/** The round play mark on a trailer's picture. */
const PlayBadge = ({ small = false }: { small?: boolean }) => (
  <span data-play-badge className="pointer-events-none absolute inset-0 flex items-center justify-center" aria-hidden="true">
    <span
      className={cn(
        'flex items-center justify-center rounded-full bg-black/60 text-white ring-1 ring-white/40 backdrop-blur-sm',
        small ? 'h-6 w-6' : 'h-12 w-12',
      )}
    >
      <Play className={cn('fill-current', small ? 'ml-px h-3 w-3' : 'ml-0.5 h-5 w-5')} />
    </span>
  </span>
);

const Thumb = ({ item, label, onOpen, onGone }: { item: Item; label: string; onOpen: () => void; onGone: () => void }) => {
  const [loaded, setLoaded] = useState(false);
  const [missing, setMissing] = useState(false);
  const ratio = ratioOf(item);
  const trailer = item.kind === 'trailer';
  return (
    <button
      type="button"
      data-shot
      onClick={onOpen}
      aria-label={label}
      className={cn(
        // Flat, as in the Store: the picture stays put on hover; the pointer says it opens.
        'relative block h-40 overflow-hidden rounded-md border border-border bg-muted ring-offset-background transition-colors hover:border-input focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 sm:h-52',
        trailer ? 'cursor-pointer' : 'cursor-zoom-in',
        !loaded && !missing && 'shimmer',
        trailer && missing && 'bg-neutral-900',
      )}
      // Reserve the picture's shape so the row doesn't jump as images arrive.
      style={{ aspectRatio: ratio ?? (loaded ? undefined : 16 / 9) }}
    >
      <StoreImage
        src={item.src}
        requestWidth={640}
        alt=""
        loading="lazy"
        decoding="async"
        draggable={false}
        onLoaded={() => setLoaded(true)}
        // A screenshot that won't load leaves the row; a trailer stays (it still plays), on a dark box.
        onUnavailable={trailer ? () => setMissing(true) : onGone}
        className={cn('h-full', ratio ? 'w-full object-cover' : 'w-auto max-w-none')}
      />
      {trailer && <PlayBadge />}
    </button>
  );
};

interface ViewerProps {
  items: Item[];
  title: string;
  index: number | null;
  onIndex: (index: number) => void;
  onClose: () => void;
  /** Where focus goes once the viewer has closed. */
  onCloseAutoFocus: (event: Event) => void;
}

/**
 * Full-screen viewer: arrows, swipe, arrow keys and thumbnails move between
 * the trailers and screenshots. A trailer plays here with the trailer page's
 * own player; the click that opened it lets it start with sound.
 */
const Viewer = ({ items, title, index, onIndex, onClose, onCloseAutoFocus }: ViewerProps) => {
  const open = index !== null;
  // While it fades out after closing (index is null by then), the viewer keeps
  // the item it showed last, never trailer 1 or screenshot 1 in its place.
  const shownLast = useRef(0);
  if (index !== null) shownLast.current = index;
  const current = index ?? shownLast.current;
  const item = items[current];
  const shot = item?.kind === 'screenshot' ? item : undefined;
  const trailer = item?.kind === 'trailer' ? item : undefined;
  const [loaded, setLoaded] = useState<string | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  // Bumped by "Try again", so the full-size picture is asked for afresh.
  const [attempt, setAttempt] = useState(0);
  const [width] = useState(viewerWidth);
  const swipe = useRef<{ x: number; y: number } | null>(null);
  const swiped = useRef(false);
  const thumbs = useRef<HTMLDivElement>(null);
  useBackToClose(open, onClose);

  const hasPrev = current > 0;
  const hasNext = current < items.length - 1;
  const prev = useCallback(() => hasPrev && onIndex(current - 1), [hasPrev, current, onIndex]);
  const next = useCallback(() => hasNext && onIndex(current + 1), [hasNext, current, onIndex]);
  const hasTrailers = items.some((i) => i.kind === 'trailer');
  const hasShots = items.some((i) => i.kind === 'screenshot');

  // Fetch the neighbouring screenshots ahead of time so moving along feels instant.
  useEffect(() => {
    if (!open) return;
    for (const i of [current - 1, current + 1]) {
      const url = items[i]?.kind === 'screenshot' ? sizedImageUrl(items[i].src, width) : undefined;
      if (url) new Image().src = url;
    }
  }, [open, current, items, width]);

  // Keep the current thumbnail in view.
  useEffect(() => {
    if (!open) return;
    thumbs.current?.querySelector<HTMLElement>('[aria-current="true"]')?.scrollIntoView({ block: 'nearest', inline: 'center' });
  }, [open, current]);

  const onKeyDown = (e: KeyboardEvent) => {
    if (isVideo(e.target)) return;
    if (e.key === 'ArrowLeft') prev();
    else if (e.key === 'ArrowRight') next();
    else if (e.key === 'Home') onIndex(0);
    else if (e.key === 'End') onIndex(items.length - 1);
    else return;
    e.preventDefault();
  };

  const onPointerDown = (e: PointerEvent) => {
    swipe.current = isVideo(e.target) ? null : { x: e.clientX, y: e.clientY };
    swiped.current = false;
  };
  const onPointerUp = (e: PointerEvent) => {
    const start = swipe.current;
    swipe.current = null;
    if (!start) return;
    const dx = e.clientX - start.x;
    const dy = e.clientY - start.y;
    if (Math.abs(dx) < SWIPE_PX || Math.abs(dx) < Math.abs(dy)) return;
    swiped.current = true;
    if (dx < 0) next();
    else prev();
  };

  const navButton =
    'absolute top-1/2 z-10 flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-full bg-white/10 text-white backdrop-blur transition-colors hover:bg-white/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white';

  return (
    <DialogPrimitive.Root open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogPrimitive.Portal>
        <DialogPrimitive.Overlay className="fixed inset-0 z-50 bg-black/90 data-[state=open]:animate-in data-[state=closed]:animate-out data-[state=closed]:fade-out-0 data-[state=open]:fade-in-0" />
        <DialogPrimitive.Content
          aria-describedby={undefined}
          aria-modal="true"
          onKeyDown={onKeyDown}
          onCloseAutoFocus={onCloseAutoFocus}
          className="fixed inset-0 z-50 flex flex-col bg-neutral-950 text-white outline-none data-[state=open]:animate-in data-[state=closed]:animate-out data-[state=closed]:fade-out-0 data-[state=open]:fade-in-0"
          data-testid="screenshot-viewer"
        >
          <div className="flex items-center justify-between gap-3 px-3 py-2 sm:px-4">
            <DialogPrimitive.Title className="min-w-0 truncate text-sm font-medium text-white/90">
              {title} <span className="sr-only">{hasTrailers && hasShots ? 'trailers and screenshots' : hasTrailers ? 'trailers' : 'screenshots'}</span>
            </DialogPrimitive.Title>
            <div className="flex shrink-0 items-center gap-2">
              <p className="text-sm tabular-nums text-white/70" aria-live="polite">
                {trailer ? (
                  trailerLabel(trailer.n, trailer.count)
                ) : (
                  <>
                    <span aria-hidden="true">
                      {item?.n} / {item?.count}
                    </span>
                    <span className="sr-only">
                      Screenshot {item?.n} of {item?.count}
                    </span>
                  </>
                )}
              </p>
              <DialogPrimitive.Close className="flex h-11 w-11 items-center justify-center rounded-full text-white/80 transition-colors hover:bg-white/10 hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white">
                <X className="h-5 w-5" aria-hidden="true" />
                <span className="sr-only">Close</span>
              </DialogPrimitive.Close>
            </div>
          </div>

          <div
            className="relative flex min-h-0 flex-1 items-center justify-center px-2 sm:px-16"
            style={{ touchAction: 'pan-y pinch-zoom' }}
            onPointerDown={onPointerDown}
            onPointerUp={onPointerUp}
            onPointerCancel={() => (swipe.current = null)}
            // A tap beside the picture closes, as in most photo viewers.
            onClick={(e) => {
              if (e.target === e.currentTarget && !swiped.current) onClose();
            }}
          >
            {/* Only while open: closing stops the trailer at once, with no sound during the fade. */}
            {open && trailer?.hls && (
              <TrailerPlayer
                key={trailer.key}
                src={trailer.hls}
                label={`${title}: ${trailerLabel(trailer.n, trailer.count)}`}
                poster={sizedImageUrl(trailer.src, width)}
                className="h-full w-full"
              />
            )}
            {shot && loaded !== shot.src && failed !== shot.src && (
              <div role="status" className="absolute">
                <Loader2 className="h-6 w-6 animate-spin text-white/60" aria-hidden="true" />
                <span className="sr-only">Loading picture</span>
              </div>
            )}
            {shot && failed === shot.src && (
              // The small copy the row already has, with a way to ask for the big one again.
              <div className="flex h-full w-full flex-col items-center justify-center gap-3 py-2">
                <div className="flex min-h-0 w-full flex-1 items-center justify-center">
                  <StoreImage
                    key={shot.src}
                    src={shot.src}
                    requestWidth={640}
                    alt={`${title} screenshot ${shot.n}`}
                    draggable={false}
                    className="h-full w-full select-none object-contain"
                  />
                </div>
                <div role="status" className="flex flex-wrap items-center justify-center gap-x-3 gap-y-2 text-sm text-white/80">
                  <span>Couldn’t load the full-size picture.</span>
                  <button
                    type="button"
                    onClick={() => {
                      setFailed(null);
                      setAttempt((a) => a + 1);
                    }}
                    className="rounded-full bg-white/10 px-3 py-1.5 font-medium text-white transition-colors hover:bg-white/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white"
                  >
                    Try again
                  </button>
                </div>
              </div>
            )}
            {shot && failed !== shot.src && (
              <StoreImage
                key={`${shot.src}#${attempt}`}
                src={shot.src}
                requestWidth={width}
                alt={`${title} screenshot ${shot.n}`}
                draggable={false}
                onLoaded={() => setLoaded(shot.src)}
                onUnavailable={() => setFailed(shot.src)}
                className="max-h-full max-w-full select-none rounded-sm object-contain"
              />
            )}
            {hasPrev && (
              <button type="button" onClick={prev} className={`${navButton} left-2 sm:left-4`} aria-label="Previous picture">
                <ChevronLeft className="h-6 w-6" aria-hidden="true" />
              </button>
            )}
            {hasNext && (
              <button type="button" onClick={next} className={`${navButton} right-2 sm:right-4`} aria-label="Next picture">
                <ChevronRight className="h-6 w-6" aria-hidden="true" />
              </button>
            )}
          </div>

          {items.length > 1 && (
            <div ref={thumbs} className="scrollbar-none flex justify-start gap-2 overflow-x-auto px-3 py-3 sm:justify-center">
              {items.map((s, i) => (
                <button
                  key={s.key}
                  type="button"
                  onClick={() => onIndex(i)}
                  aria-label={s.kind === 'trailer' ? `Show ${trailerLabel(s.n, s.count).replace(/ of \d+$/, '').toLowerCase()}` : `Show screenshot ${s.n}`}
                  aria-current={i === current ? 'true' : undefined}
                  className={cn(
                    'relative h-12 shrink-0 overflow-hidden rounded border-2 bg-neutral-900 transition-opacity focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white sm:h-14',
                    i === current ? 'border-white opacity-100' : 'border-transparent opacity-50 hover:opacity-80',
                  )}
                  style={{ aspectRatio: ratioOf(s) ?? 16 / 9 }}
                >
                  <StoreImage src={s.src} requestWidth={160} alt="" loading="lazy" decoding="async" draggable={false} className="h-full w-full object-cover" />
                  {s.kind === 'trailer' && <PlayBadge small />}
                </button>
              ))}
            </div>
          )}
        </DialogPrimitive.Content>
      </DialogPrimitive.Portal>
    </DialogPrimitive.Root>
  );
};

/**
 * The app page's trailers and screenshots: a scrolling row (with arrows on
 * larger screens), trailers first, that opens a full-screen viewer on this
 * page. Nothing opens a new tab or leaves the page. Every screenshot is in
 * the row (each loads as it scrolls into view); the viewer fetches only the
 * full-size picture shown and its neighbours. Screenshots that fail to load
 * drop out of both the row and the viewer, and the viewer stays on the
 * picture it shows. Trailers always stay, so trailer n is the one
 * /watch/{id}/{n} and the Windows app play.
 */
export const ScreenshotGallery = ({ shots, trailers = [], title }: ScreenshotGalleryProps) => {
  const [gone, setGone] = useState<ReadonlySet<string>>(() => new Set());
  // The open item, by its key: screenshots before it can drop out while it is open.
  const [open, setOpen] = useState<string | null>(null);
  const [edges, setEdges] = useState({ start: true, end: true });
  const strip = useRef<HTMLUListElement>(null);
  const lastIndex = useRef(0);

  const keptShots = shots.filter((s) => !gone.has(s.src));
  const visible: Item[] = [
    ...trailers.map((t, i) => ({ key: `trailer:${i}:${t.hls}`, kind: 'trailer' as const, src: t.image, width: t.width, height: t.height, hls: t.hls, n: i + 1, count: trailers.length })),
    ...keptShots.map((s, i) => ({ key: s.src, kind: 'screenshot' as const, src: s.src, width: s.width, height: s.height, n: i + 1, count: keptShots.length })),
  ];
  let index: number | null = open === null ? null : visible.findIndex((s) => s.key === open);
  // The open one dropped out itself: show the one that took its place (or the new last one).
  if (index === -1) index = visible.length > 0 ? Math.min(lastIndex.current, visible.length - 1) : null;
  if (index !== null) lastIndex.current = index;
  const shown = index === null ? null : visible[index].key;
  useEffect(() => {
    if (open !== null && shown !== open) setOpen(shown);
  }, [open, shown]);

  // Back on the page, focus the thumbnail of the item last viewed
  // (Radix only knows how to return focus to its own trigger button).
  const focusLastViewed = (event: Event) => {
    event.preventDefault();
    const thumb = strip.current?.querySelectorAll<HTMLButtonElement>('button[data-shot]')[lastIndex.current];
    thumb?.focus({ preventScroll: true });
    thumb?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  };

  const updateEdges = useCallback(() => {
    const el = strip.current;
    if (!el) return;
    setEdges({ start: el.scrollLeft <= 4, end: el.scrollLeft + el.clientWidth >= el.scrollWidth - 4 });
  }, []);

  useEffect(() => {
    updateEdges();
    const el = strip.current;
    if (!el || typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(updateEdges);
    observer.observe(el);
    return () => observer.disconnect();
  }, [updateEdges, visible.length]);

  const scrollStrip = (direction: 1 | -1) => {
    const el = strip.current;
    if (el) el.scrollBy({ left: direction * el.clientWidth * 0.8, behavior: 'smooth' });
  };

  if (visible.length === 0) return null;

  const arrow =
    'absolute top-1/2 z-10 hidden h-9 w-9 -translate-y-1/2 items-center justify-center rounded-full border border-border bg-card/95 text-foreground transition-colors hover:bg-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring sm:flex';

  return (
    <div className="relative">
      <ul ref={strip} onScroll={updateEdges} className="scrollbar-none flex snap-x gap-3 overflow-x-auto pb-1">
        {visible.map((item) => (
          <li key={item.key} className="shrink-0 snap-start">
            <Thumb
              item={item}
              label={item.kind === 'trailer' ? playLabel(item, title) : `Open screenshot ${item.n} of ${item.count}`}
              onOpen={() => setOpen(item.key)}
              onGone={() => setGone((prev) => new Set(prev).add(item.src))}
            />
          </li>
        ))}
      </ul>
      {!edges.start && (
        <button type="button" onClick={() => scrollStrip(-1)} className={`${arrow} left-2`} aria-label="Scroll screenshots left">
          <ChevronLeft className="h-5 w-5" aria-hidden="true" />
        </button>
      )}
      {!edges.end && (
        <button type="button" onClick={() => scrollStrip(1)} className={`${arrow} right-2`} aria-label="Scroll screenshots right">
          <ChevronRight className="h-5 w-5" aria-hidden="true" />
        </button>
      )}
      <Viewer
        items={visible}
        title={title}
        index={index}
        onIndex={(i) => setOpen(visible[i]?.key ?? null)}
        onClose={() => setOpen(null)}
        onCloseAutoFocus={focusLastViewed}
      />
    </div>
  );
};

export default ScreenshotGallery;
