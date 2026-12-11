import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ArrowLeft, Expand, Loader2 } from 'lucide-react';
import { SEO } from '@/components/SEO';
import { TrailerPlayer } from '@/components/TrailerPlayer';
import { useProductDetails } from '@/hooks/useStoreApi';
import { getApiError } from '@/services/api';
import { appFacts } from '@/lib/appFacts';
import { PRODUCT_ID_RE, appPath } from '@/lib/appSeo';
import { shortTrailerTitle, trailerLabel, watchPath } from '@/lib/trailers.js';
import { sizedImageUrl } from '@/lib/safeUrl';

const backLink =
  'inline-flex min-w-0 max-w-full items-center gap-1.5 rounded-md text-sm text-white/80 transition-colors hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white';

/** The page around the video: dark, filling the window, with nothing of the site's own header or footer. */
const Frame = ({ children }: { children: ReactNode }) => (
  <div className="flex h-[100dvh] flex-col bg-neutral-950 text-white">{children}</div>
);

/** A plain message where the video would be, with one way on. */
const Message = ({ title, children }: { title: string; children: ReactNode }) => (
  <Frame>
    <SEO title={title} noindex />
    <main className="flex flex-1 flex-col items-center justify-center gap-4 px-6 text-center">
      <h1 className="text-lg font-semibold sm:text-xl">{title}</h1>
      {children}
    </main>
  </Frame>
);

const homeLink = (
  <Link to="/" className={backLink}>
    Go to the home page
  </Link>
);

/**
 * A trailer missing from the app's details is looked for once more after this
 * long: the backend answers without trailers when the Store is slow to list
 * them, and has them a few seconds later.
 */
const LOOK_AGAIN_MS = 3000;

/**
 * DanStore's trailer page, /watch/{productId}/{n}: trailer n (from 1) of an
 * app, filling the window. The Windows app's trailer button opens this
 * address, numbering the trailers as the backend does. Kept out of search
 * engines (vercel.json also sends X-Robots-Tag) and out of the sitemap.
 */
const Watch = () => {
  const { productId = '', n = '' } = useParams();
  const id = productId.toUpperCase();
  const isProductId = PRODUCT_ID_RE.test(id);
  const number = /^[1-9]\d{0,2}$/.test(n) ? Number(n) : 0;
  const { data, error, isPending, refetch } = useProductDetails(isProductId ? { id, type: 'ProductId', environment: 'Production' } : null);
  const stage = useRef<HTMLElement>(null);

  // Trailer n isn't in the details: still loading, to the person, while it is looked for once more.
  const thisTrailer = `${id}/${number}`;
  const [lookedAgain, setLookedAgain] = useState<string | null>(null);
  const missing = isProductId && number > 0 && !!data?.found && !(data.trailers ?? [])[number - 1];
  const lookingAgain = missing && lookedAgain !== thisTrailer;
  useEffect(() => {
    if (!lookingAgain) return;
    let current = true;
    const timer = setTimeout(() => {
      void refetch().finally(() => {
        if (current) setLookedAgain(thisTrailer);
      });
    }, LOOK_AGAIN_MS);
    return () => {
      current = false;
      clearTimeout(timer);
    };
  }, [lookingAgain, thisTrailer, refetch]);

  const notFound = <Message title="We couldn’t find this trailer.">{homeLink}</Message>;
  if (!isProductId) return notFound;

  if (error && !data) {
    const status = getApiError(error).status;
    if (status === 404) return notFound;
    if (typeof navigator !== 'undefined' && navigator.onLine === false) {
      return (
        <Message title="You’re offline.">
          <p role="status" className="text-sm text-white/80">
            You’re offline. Connect to the internet to watch this trailer.
          </p>
        </Message>
      );
    }
    return (
      <Message title="This trailer won’t play right now.">
        <button
          type="button"
          onClick={() => refetch()}
          className="rounded-full bg-white/15 px-4 py-2 text-sm font-medium text-white transition-colors hover:bg-white/25 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white"
        >
          Try again
        </button>
      </Message>
    );
  }

  if (isPending || !data || lookingAgain) {
    return (
      <Frame>
        <SEO title="Trailer" noindex />
        <main className="flex flex-1 items-center justify-center">
          <div role="status">
            <Loader2 className="h-8 w-8 animate-spin text-white/70" aria-hidden="true" />
            <span className="sr-only">Loading trailer</span>
          </div>
        </main>
      </Frame>
    );
  }

  if (!data.found) return notFound;

  const name = appFacts(data).name;
  const trailers = data.trailers ?? [];
  const trailer = number > 0 ? trailers[number - 1] : undefined;
  const back = (
    <Link to={appPath(id)} className={backLink}>
      <ArrowLeft className="h-4 w-4 shrink-0" aria-hidden="true" />
      <span className="truncate">Back to {name}</span>
    </Link>
  );
  if (!trailer) return <Message title="We couldn’t find this trailer.">{back}</Message>;

  const label = trailerLabel(number, trailers.length);
  const storeTitle = shortTrailerTitle(trailer.title);

  // The video and its controls fill the screen; iPhones only let a video itself go full screen.
  const fullScreen = () => {
    const element = stage.current;
    const video = element?.querySelector('video') as (HTMLVideoElement & { webkitEnterFullscreen?: () => void }) | null;
    if (element?.requestFullscreen) element.requestFullscreen().catch(() => video?.webkitEnterFullscreen?.());
    else video?.webkitEnterFullscreen?.();
  };

  return (
    <Frame>
      <SEO
        title={`${name}: ${label}`}
        description={`Watch the trailer for ${name}, from its Microsoft Store listing.`}
        path={watchPath(id, number)}
        noindex
      />
      <header className="flex items-start gap-3 px-4 py-3 sm:items-center sm:px-6">
        <div className="min-w-0 flex-1">
          {back}
          <h1 className="mt-1 truncate text-lg font-semibold sm:text-xl">{name}</h1>
          <p className="truncate text-sm text-white/70">
            {label}
            {storeTitle && ` · ${storeTitle}`}
          </p>
        </div>
        <button
          type="button"
          onClick={fullScreen}
          className="inline-flex shrink-0 items-center gap-2 rounded-full bg-white/10 px-3.5 py-2 text-sm font-medium text-white transition-colors hover:bg-white/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white"
        >
          <Expand className="h-4 w-4" aria-hidden="true" />
          Full screen
        </button>
      </header>
      <main ref={stage} className="min-h-0 flex-1 bg-black">
        <TrailerPlayer
          key={trailer.hls}
          src={trailer.hls}
          label={`${name}: ${label}`}
          poster={sizedImageUrl(trailer.image, 1280)}
          className="h-full w-full"
        />
      </main>
    </Frame>
  );
};

export default Watch;
