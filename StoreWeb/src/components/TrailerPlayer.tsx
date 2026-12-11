import { useEffect, useRef, useState } from 'react';
import type Hls from 'hls.js';
import { Loader2, Play } from 'lucide-react';
import { pickStartLevel } from '@/lib/trailers.js';
import { safeLinkUrl } from '@/lib/safeUrl';
import { cn } from '@/lib/utils';

interface TrailerPlayerProps {
  /** The trailer's HLS playlist (.m3u8), as the backend's `hls` gives it. */
  src: string;
  /** What the video is, for screen readers: "Halo Infinite: Trailer 1 of 2". */
  label: string;
  /** The trailer's picture, shown until the video starts. */
  poster?: string;
  className?: string;
}

type Status = 'starting' | 'click-to-play' | 'playing' | 'failed' | 'offline';

const isOffline = () => typeof navigator !== 'undefined' && navigator.onLine === false;

// Media Source Extensions: hls.js feeds the video through them. Safari on
// older iPhones has none, and plays HLS itself instead.
const hasMediaSource = () => typeof window !== 'undefined' && ('MediaSource' in window || 'ManagedMediaSource' in window);

const button =
  'inline-flex items-center justify-center gap-2 rounded-full font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white';

/**
 * Plays a Store trailer, the same on the trailer page (/watch/...) and in
 * the app page's viewer. The Store keeps each trailer as HLS: pictures in
 * rungs from 180p to 1080p, sound in separate tracks (one per language),
 * captions in more. hls.js (loaded only now, when a trailer plays) starts on
 * the 720p rung and then follows the measured speed; browsers without
 * Media Source Extensions play the playlist themselves. Sound is the
 * playlist's own default language; captions are off until chosen in the
 * video's controls.
 *
 * It starts straight away, with sound. A browser that won't allow that gets
 * a big "Play trailer" button: the video is never muted to get round it.
 */
export const TrailerPlayer = ({ src, label, poster, className }: TrailerPlayerProps) => {
  const video = useRef<HTMLVideoElement>(null);
  const [status, setStatus] = useState<Status>(() => (isOffline() ? 'offline' : 'starting'));
  // Bumped by "Try again" and by the connection coming back: starts afresh.
  const [attempt, setAttempt] = useState(0);
  const link = safeLinkUrl(src);

  useEffect(() => {
    const element = video.current;
    if (!element) return;
    if (isOffline()) {
      setStatus('offline');
      return;
    }
    setStatus('starting');
    let stopped = false;
    let hls: Hls | null = null;

    const fail = () => {
      if (stopped) return;
      hls?.destroy();
      hls = null;
      setStatus(isOffline() ? 'offline' : 'failed');
    };
    const play = () => {
      element.play().catch((error: unknown) => {
        if (stopped) return;
        // Autoplay with sound refused: ask for a click. (An AbortError only
        // means a newer load took over.)
        if ((error as { name?: string } | null)?.name === 'NotAllowedError') setStatus('click-to-play');
      });
    };
    const playNatively = () => {
      if (!element.canPlayType('application/vnd.apple.mpegurl')) return fail();
      element.addEventListener('error', fail);
      element.src = src;
      play();
    };
    const onPlaying = () => !stopped && setStatus('playing');
    // Gone offline before the trailer got going: say so now rather than after the player's retries.
    const onOffline = () => {
      if (!stopped && !element.currentTime) fail();
    };
    element.addEventListener('playing', onPlaying);
    window.addEventListener('offline', onOffline);

    if (!link) {
      fail();
    } else if (!hasMediaSource()) {
      playNatively();
    } else {
      import('hls.js')
        .then(({ default: HlsPlayer }) => {
          if (stopped) return;
          if (!HlsPlayer.isSupported()) return playNatively();
          const player = new HlsPlayer({ autoStartLoad: false });
          hls = player;
          player.on(HlsPlayer.Events.MANIFEST_PARSED, () => {
            player.startLevel = pickStartLevel(player.levels.map((level) => ({ height: level.height, bitrate: level.bitrate })));
            // Captions stay off until chosen, even when the playlist marks a default.
            player.subtitleTrack = -1;
            player.startLoad();
            play();
          });
          player.on(HlsPlayer.Events.ERROR, (_event, data) => {
            if (data.fatal) fail();
          });
          player.attachMedia(element);
          player.loadSource(src);
        })
        // The player's code didn't arrive (offline, or the site was updated meanwhile).
        .catch(fail);
    }

    return () => {
      stopped = true;
      element.removeEventListener('playing', onPlaying);
      element.removeEventListener('error', fail);
      window.removeEventListener('offline', onOffline);
      hls?.destroy();
      element.removeAttribute('src');
      element.load();
    };
  }, [src, link, attempt]);

  // Offline: start again by itself once the connection is back.
  useEffect(() => {
    if (status !== 'offline') return;
    const retry = () => setAttempt((a) => a + 1);
    window.addEventListener('online', retry);
    return () => window.removeEventListener('online', retry);
  }, [status]);

  return (
    <div className={cn('relative flex items-center justify-center bg-black', className)}>
      <video
        ref={video}
        controls={status === 'playing' || status === 'click-to-play' || status === 'starting'}
        playsInline
        preload="auto"
        poster={poster}
        aria-label={label}
        className={cn('h-full w-full object-contain', (status === 'failed' || status === 'offline') && 'opacity-30')}
      />

      {status === 'starting' && (
        <div role="status" className="pointer-events-none absolute">
          <Loader2 className="h-8 w-8 animate-spin text-white/70" aria-hidden="true" />
          <span className="sr-only">Loading trailer</span>
        </div>
      )}

      {status === 'click-to-play' && (
        <button
          type="button"
          onClick={() => {
            setStatus('starting');
            video.current?.play().catch((error: unknown) => {
              if ((error as { name?: string } | null)?.name === 'NotAllowedError') setStatus('click-to-play');
            });
          }}
          className={`${button} absolute bg-white px-6 py-3.5 text-base text-neutral-900 shadow-lg hover:bg-white/90 sm:px-8 sm:py-4 sm:text-lg`}
        >
          <Play className="h-6 w-6 fill-current" aria-hidden="true" />
          Play trailer
        </button>
      )}

      {status === 'offline' && (
        <p role="status" className="absolute max-w-sm px-6 text-center text-sm text-white sm:text-base">
          You’re offline. Connect to the internet to watch this trailer.
        </p>
      )}

      {status === 'failed' && (
        <div role="status" className="absolute flex max-w-sm flex-col items-center gap-3 px-6 text-center text-sm text-white sm:text-base">
          <p>This trailer won’t play right now.</p>
          <button
            type="button"
            onClick={() => setAttempt((a) => a + 1)}
            className={`${button} bg-white/15 px-4 py-2 text-sm text-white hover:bg-white/25`}
          >
            Try again
          </button>
          {link && (
            <a href={link} className="text-xs text-white/70 underline underline-offset-2 hover:text-white">
              Open the video file
            </a>
          )}
        </div>
      )}
    </div>
  );
};

export default TrailerPlayer;
