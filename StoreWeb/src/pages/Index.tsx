import { Fragment } from 'react';
import { useLocation, useParams } from 'react-router-dom';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import { SEO } from '@/components/SEO';
import SearchTab from '@/components/SearchTab';
import PackagesTab from '@/components/PackagesTab';
import QueryTab from '@/components/QueryTab';
import ConvertTab from '@/components/ConvertTab';
import { PRODUCT_ID_RE, appPath } from '@/lib/appSeo';
import { useSession } from '@/contexts/SessionContext';

// Per-tool page metadata: gives each tool route a distinct, crawlable H1 and
// unique SEO title/description/canonical (instead of every route sharing one).
const TOOL_META: Record<string, { h1: string; intro: string; title: string; description: string; path: string }> = {
  search: {
    h1: 'Download Microsoft Store apps as package files',
    intro:
      'Search the Store or paste a Store link. DanStore lists every package Microsoft publishes for an app, picks the ones your PC needs, and links straight to Microsoft’s servers.',
    title: 'Download Microsoft Store apps as package files | DanStore',
    description:
      'Search the Microsoft Store, look up any app’s IDs, and download the MSIX and APPX files Microsoft publishes for it, straight from Microsoft’s servers.',
    path: '/',
  },
  packages: {
    h1: 'Package lookup',
    intro: 'Paste a Store link or Product ID to list every file Microsoft publishes for an app, with checksums and the exact set your PC needs.',
    title: 'Microsoft Store package lookup',
    description:
      'List the MSIX, APPX and dependency packages Microsoft publishes for a Store app, with architectures, versions, SHA checksums and direct download links.',
    path: '/packages',
  },
  query: {
    h1: 'App details',
    intro: 'Publisher, requirements, permissions and every identifier Microsoft uses for an app.',
    title: 'Microsoft Store app details',
    description: 'Look up a Microsoft Store app by link or Product ID to see its publisher, requirements, permissions and identifiers.',
    path: '/query',
  },
  convert: {
    h1: 'ID converter',
    intro: 'Turn one Microsoft Store identifier into all the others, from Product IDs and package family names to legacy Windows Phone and Xbox IDs.',
    title: 'Microsoft Store ID converter',
    description: 'Convert between Microsoft Store identifiers: Product ID, package family name, Windows Update category ID and legacy IDs.',
    path: '/convert',
  },
};

const STEPS = [
  { title: 'Search or paste a link', text: 'Find any app in the Microsoft Store for your region, or paste its Store link.' },
  { title: 'Get the files your PC needs', text: 'DanStore picks the app package and the dependencies for your processor.' },
  { title: 'Download from Microsoft', text: 'Files come straight from Microsoft’s servers, with SHA-256 checksums to prove it.' },
];

/** How the site works, beside the home page's heading on wide screens. */
const HowItWorks = () => (
  <ol className="fluent-card hidden p-5 lg:block" aria-label="How DanStore works">
    {STEPS.map((step, i) => (
      <li key={step.title} className="flex gap-3 [&+li]:mt-4">
        <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-primary/10 font-mono text-xs font-medium text-primary">
          {i + 1}
        </span>
        <span>
          <span className="block text-sm font-medium text-foreground">{step.title}</span>
          <span className="mt-0.5 block text-[0.8125rem] leading-relaxed text-muted-foreground">{step.text}</span>
        </span>
      </li>
    ))}
  </ol>
);

const Index = () => {
  const location = useLocation();
  const { id } = useParams();
  const { restoreKey } = useSession();

  // Determine active tab based on path
  const path = location.pathname;
  let activeTab = 'search';
  if (path.startsWith('/packages')) activeTab = 'packages';
  else if (path.startsWith('/query') || path.startsWith('/product')) activeTab = 'query';
  else if (path.startsWith('/convert')) activeTab = 'convert';

  // An app's own page (/product/:id): the app view supplies the <h1> and its
  // own SEO tags; until it loads, the canonical already names this page.
  const appPageId = path.startsWith('/product/') && id && PRODUCT_ID_RE.test(id) ? id : null;
  const meta = TOOL_META[activeTab] ?? TOOL_META.search;
  const isHome = activeTab === 'search';

  const renderContent = () => {
    switch (activeTab) {
      case 'packages':
        return <PackagesTab initialProductId={id} />;
      case 'query':
        return <QueryTab initialProductId={id} />;
      case 'convert':
        return <ConvertTab />;
      default:
        return <SearchTab />;
    }
  };

  return (
    <div className="flex min-h-screen flex-col bg-background">
      <Header />

      <main className={`container flex-1 ${isHome ? 'pb-16 pt-10 sm:pt-16' : 'pb-16 pt-8 sm:pt-10'}`}>
        {appPageId ? (
          <SEO title={meta.title} description={meta.description} path={appPath(appPageId)} />
        ) : (
          <>
            <SEO title={meta.title} description={meta.description} path={meta.path} />
            <div className={isHome ? 'mb-8 max-w-3xl lg:grid lg:max-w-none lg:grid-cols-[minmax(0,1fr)_16rem] lg:items-start lg:gap-10 xl:grid-cols-[minmax(0,48rem)_minmax(0,1fr)] xl:gap-12' : 'mb-8 max-w-2xl'}>
              <div>
                <h1
                  className={
                    isHome
                      ? 'text-[2rem] leading-[1.1] tracking-[-0.025em] text-foreground sm:text-[2.75rem]'
                      : 'text-2xl tracking-[-0.02em] text-foreground sm:text-[1.75rem]'
                  }
                >
                  {meta.h1}
                </h1>
                <p className={`mt-3 text-muted-foreground ${isHome ? 'text-base leading-relaxed sm:text-lg' : 'text-[0.9375rem] leading-relaxed'}`}>
                  {meta.intro}
                </p>
              </div>
              {isHome && <HowItWorks />}
            </div>
          </>
        )}
        {/* The tools read the saved session when they mount. */}
        <Fragment key={restoreKey}>{renderContent()}</Fragment>
      </main>

      <Footer />
    </div>
  );
};

export default Index;
