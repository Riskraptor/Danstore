// App trailers: their names, their page, and the quality they start at.
// Plain JavaScript so api/_appPage.js (the server-rendered app page) can
// use the same words as the site. Types in trailers.d.ts.

/** Store titles longer than this are mostly picture descriptions; the page leaves them out. */
const MAX_TITLE = 60;

/** The quality a trailer starts at: 720p, or the next size up when the playlist has no 720p. */
const START_HEIGHT = 720;

/**
 * DanStore's page for an app's trailer n (from 1, in the order the backend
 * and the Windows app list them). The Windows app opens this same address.
 */
export const watchPath = (productId, n) => `/watch/${String(productId).toUpperCase()}/${n}`;

/** "Trailer 1 of 2", or just "Trailer" when the app has one. */
export const trailerLabel = (n, count) => (count > 1 ? `Trailer ${n} of ${count}` : 'Trailer');

/** The app page's heading over its row of trailers and screenshots. */
export const mediaHeading = (trailers, screenshots) =>
  trailers > 0 && screenshots > 0 ? 'Trailers and screenshots' : trailers > 0 ? 'Trailers' : 'Screenshots';

/** The Store's own title for a trailer, when it is short enough to read as one. */
export const shortTrailerTitle = (title) => {
  const text = typeof title === 'string' ? title.trim() : '';
  return text && text.length <= MAX_TITLE ? text : undefined;
};

/**
 * Which rung of the playlist to start on: the smallest picture 720 pixels
 * tall or taller (the cheapest, when two are that size), else the biggest
 * there is. The player then follows the measured speed. -1 (the player's
 * own choice) when the playlist gives no sizes.
 */
export const pickStartLevel = (levels) => {
  let best = -1;
  levels.forEach((level, i) => {
    const height = level.height ?? 0;
    if (height <= 0) return;
    if (best === -1) {
      best = i;
      return;
    }
    const current = levels[best];
    const tall = height >= START_HEIGHT;
    const currentTall = current.height >= START_HEIGHT;
    const better =
      tall !== currentTall
        ? tall
        : height !== current.height
          ? (tall ? height < current.height : height > current.height)
          : level.bitrate < current.bitrate;
    if (better) best = i;
  });
  return best;
};
