import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import {
  AppWindow,
  ArrowDown,
  ArrowRight,
  ArrowRightLeft,
  Boxes,
  Check,
  FolderDown,
  Gauge,
  Info,
  LayoutList,
  Link2,
  MousePointerClick,
  PackageOpen,
  RefreshCw,
  SunMoon,
  Zap,
  type LucideIcon,
} from 'lucide-react';
import PageLayout from '@/components/PageLayout';
import { SEO, breadcrumbLd, faqLd } from '@/components/SEO';
import { WindowsDownload } from '@/components/WindowsDownload';
import { LogoMark } from '@/components/Logo';
import { Button } from '@/components/ui/button';
import { Screenshot, ThemedHomeScreenshot, WindowFrame } from '@/components/windows/AppScreenshot';
import { ComparisonTables } from '@/components/windows/ComparisonTables';
import { WINDOWS_COMPARISON, comparisonHighlights } from '@/content/windowsComparison';
import type { ScreenshotSlot } from '@/content/windowsScreenshots';
import { SITE } from '@/lib/site';

const PATH = '/windows';
const NAME = `${SITE.name} for Windows`;

const KEY_POINTS = ['Free, with no Microsoft account or sign-in', 'Apps come straight from Microsoft’s servers', 'Every file checked before it installs'];

// What the app really does. Keep this list to shipped features only.
const FEATURES: { icon: LucideIcon; title: string; text: string }[] = [
  {
    icon: MousePointerClick,
    title: 'One click, no sign-in',
    text: 'Install Store apps and games without a Microsoft account, straight from Microsoft’s own servers. The frameworks each app needs are installed with it.',
  },
  {
    icon: RefreshCw,
    title: 'Updates for every Store app',
    text: 'Including apps the Microsoft Store installed. Update everything at once, ignore an update, check on a schedule, or let updates install automatically.',
  },
  {
    icon: Gauge,
    title: 'Fast, checked downloads',
    text: 'Several connections per file, a speed limit if you want one, and pause and resume. A stopped download picks up where it left off, even after a restart. Every file is checked against Microsoft’s published hash before it installs.',
  },
  {
    icon: AppWindow,
    title: 'Desktop apps too',
    text: 'The desktop (Win32) apps listed in the Store install as well. DanStore prefers per-user installers, so most installs need no admin prompt.',
  },
  {
    icon: LayoutList,
    title: 'Your library',
    text: 'Store apps and desktop programs in one list, with filters and sorting. Open an app, open its folder or uninstall it.',
  },
  {
    icon: Boxes,
    title: 'Starter packs',
    text: 'Developer, Everyday, Work and Creators packs install a whole set of free apps at once.',
  },
  {
    icon: ArrowRightLeft,
    title: 'Move to a new PC',
    text: 'Export the list of apps you have installed, then import it on a new PC to reinstall everything.',
  },
  {
    icon: FolderDown,
    title: 'Keep the installers',
    text: 'Download an app’s installer files to a folder instead of installing them.',
  },
  {
    icon: PackageOpen,
    title: 'Open package files',
    text: 'Double-click an .msix, .appx or .msixbundle file to install it, or drag it onto the window.',
  },
  {
    icon: Link2,
    title: 'Links that open apps',
    text: 'danstore:// links, pasted Store links and product IDs go straight to the app.',
  },
  {
    icon: SunMoon,
    title: 'Light and dark, with Mica',
    text: 'Light and dark themes with Mica, and keyboard shortcuts such as Ctrl+K to search.',
  },
  {
    icon: Zap,
    title: 'Small, fast and safe to update',
    text: 'A native program compiled ahead of time, so there is no .NET runtime to install. It keeps itself up to date, and only installs an update signed with DanStore’s own key.',
  },
];

// Screenshots with a few words each, alternating sides on wide screens.
const TOUR: { slot: ScreenshotSlot; title: string; text: string; alt: string }[] = [
  {
    slot: 'app-page',
    title: 'Every app gets a proper page',
    text: 'Screenshots, a description, ratings and what the app needs, with one button to install, update or open it.',
    alt: 'Spotify’s page in DanStore for Windows, with a Get button, its rating, size, screenshots, description and details',
  },
  {
    slot: 'downloads-progress',
    title: 'Downloads you can follow',
    text: 'See how much is done, how fast it’s going and how long is left. Pause, resume or cancel at any time, and choose how many downloads run at once.',
    alt: 'The Downloads page in DanStore for Windows, with a download in progress showing its size, speed and time left',
  },
  {
    slot: 'updates',
    title: 'Updates for every Store app',
    text: 'DanStore finds new versions of the Store apps on your PC, including ones the Microsoft Store installed, with each download size up front. It offers only the ones your PC can install, and keeps them up to date even while it’s closed.',
    alt: 'The Updates page in DanStore for Windows saying every app on the PC is up to date',
  },
];

const REQUIREMENTS: { term: string; detail: string }[] = [
  { term: 'Windows', detail: 'Windows 10 version 1809 or later, or Windows 11' },
  { term: 'Processor', detail: 'x64 (Intel or AMD) or ARM64' },
  { term: 'Also needed', detail: 'Nothing else: no .NET runtime to install, no Microsoft account' },
];

// Plain-text answers feed the FAQ structured data; `more` adds on-page links.
const FAQS: { q: string; a: string; more?: ReactNode }[] = [
  {
    q: 'Why does Windows SmartScreen warn me about the installer?',
    a: 'The installer isn’t code-signed yet, so SmartScreen may show “Windows protected your PC” the first time you run it. Select More info, then Run anyway. To make sure the file is the one published here, compare its SHA-256 checksum with the one under Verify download.',
  },
  {
    q: 'Do I need a Microsoft account?',
    a: 'No. DanStore installs Store apps and games without a Microsoft account or sign-in, and downloads them straight from Microsoft’s servers.',
  },
  {
    q: 'Which download do I need?',
    a: 'The setup for your PC’s processor. Most PCs need x64; PCs with an Arm processor need ARM64. When your browser reports your processor, the download button picks the right one. The portable .zip is the same app without a setup program.',
    more: (
      <>
        {' '}
        <Link to="/guides/x64-vs-arm64">How to check your processor</Link>.
      </>
    ),
  },
  {
    q: 'Does it install desktop programs too?',
    a: 'Yes, the desktop (Win32) apps listed in the Store. DanStore prefers their per-user installers, so most install without an administrator prompt.',
  },
  {
    q: 'How is it different from the DanStore website?',
    a: 'The website lists the package files Microsoft publishes for an app, for you to download and install yourself. The Windows app does the whole job: it downloads and checks each app, installs it with the frameworks it needs, and keeps it up to date.',
  },
  {
    q: 'Is DanStore made by Microsoft?',
    a: `No. ${SITE.independence}`,
  },
];

const h2 = 'text-[1.625rem] font-semibold leading-tight tracking-[-0.02em] text-foreground sm:text-[2rem]';
const lead = 'mt-3 max-w-2xl text-[0.9375rem] leading-relaxed text-muted-foreground sm:text-base';
const textLink = 'font-medium text-primary underline-offset-4 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring rounded-sm';

const HERO_SIZES = '(min-width: 1280px) 720px, (min-width: 1024px) 56vw, calc(100vw - 2rem)';
const TOUR_SIZES = '(min-width: 1280px) 680px, (min-width: 1024px) 55vw, calc(100vw - 2rem)';

const Hero = () => (
  <section
    aria-labelledby="windows-heading"
    className="relative isolate overflow-hidden sm:rounded-2xl sm:border sm:border-border sm:bg-card/60 sm:p-8 sm:shadow-card lg:p-10"
  >
    {/* A soft accent glow behind the screenshot, like light through Mica. */}
    <div
      aria-hidden="true"
      className="pointer-events-none absolute -right-40 -top-40 -z-10 hidden h-[36rem] w-[36rem] bg-[radial-gradient(closest-side,hsl(var(--primary)/0.16),transparent)] sm:block"
    />
    <div className="grid gap-10 lg:grid-cols-[minmax(0,27rem)_minmax(0,1fr)] lg:items-center lg:gap-12">
      <div>
        <p className="inline-flex items-center gap-2 rounded-full border border-border bg-control py-1 pl-1.5 pr-3 text-[0.8125rem] font-medium text-muted-foreground shadow-card">
          <LogoMark size={18} />
          Desktop app for Windows 10 and 11
        </p>
        <h1 id="windows-heading" className="mt-4 text-[2.25rem] leading-[1.08] tracking-[-0.03em] text-foreground sm:text-[3rem]">
          {NAME}
        </h1>
        <p className="mt-4 text-base leading-relaxed text-muted-foreground sm:text-[1.0625rem]">
          An alternative to the Microsoft Store app. Install Store apps and games in one click, and keep every Store app on
          your PC up to date.
        </p>
        <ul className="mt-5 space-y-2 text-[0.9375rem] text-foreground">
          {KEY_POINTS.map((point) => (
            <li key={point} className="flex items-start gap-2.5">
              <span className="mt-0.5 flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-success/10 text-success">
                <Check className="h-3.5 w-3.5" strokeWidth={2.5} aria-hidden="true" />
              </span>
              {point}
            </li>
          ))}
        </ul>
        <div id="download" className="mt-7 scroll-mt-24">
          <WindowsDownload />
        </div>
        <p className="mt-4 flex gap-2 text-[0.8125rem] leading-relaxed text-muted-foreground">
          <Info className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
          <span>
            The installer isn’t code-signed yet, so Windows SmartScreen may warn you the first time you run it. Select{' '}
            <strong className="font-medium text-foreground">More info</strong>, then{' '}
            <strong className="font-medium text-foreground">Run anyway</strong>.
          </span>
        </p>
      </div>
      <WindowFrame>
        <ThemedHomeScreenshot sizes={HERO_SIZES} priority />
      </WindowFrame>
    </div>
  </section>
);

const Highlights = () => {
  const highlights = comparisonHighlights();
  if (highlights.length === 0) return null;
  return (
    <section className="mt-16 sm:mt-24" aria-labelledby="results-heading">
      <div className="flex flex-wrap items-end justify-between gap-x-6 gap-y-3">
        <div>
          <h2 id="results-heading" className={h2}>
            In our side-by-side tests
          </h2>
          <p className={lead}>We timed DanStore and the Microsoft Store doing the same things on the same PC and connection.</p>
        </div>
        <a href="#compare" className={`${textLink} inline-flex items-center gap-1 text-sm`}>
          Every result, including where DanStore is behind
          <ArrowDown className="h-3.5 w-3.5" aria-hidden="true" />
        </a>
      </div>
      <ul className="mt-7 grid gap-4 sm:grid-cols-3">
        {highlights.map((h) => (
          <li key={h.id} className="fluent-card flex flex-col p-5">
            <p className="font-display text-[2rem] font-semibold leading-none tracking-[-0.03em] text-foreground">{h.value}</p>
            <p className="mb-4 mt-2 text-[0.9375rem] leading-snug text-foreground">{h.label}</p>
            <p className="mt-auto border-t border-border pt-3 text-[0.8125rem] leading-relaxed text-muted-foreground">{h.versus}</p>
          </li>
        ))}
      </ul>
      {WINDOWS_COMPARISON.awaitingNewMeasurements && (
        <p className="mt-3 text-[0.8125rem] text-muted-foreground">Results for DanStore {WINDOWS_COMPARISON.danStoreVersion}.</p>
      )}
    </section>
  );
};

const Features = () => (
  <section className="mt-16 sm:mt-24" aria-labelledby="features-heading">
    <h2 id="features-heading" className={h2}>
      What it does
    </h2>
    <p className={lead}>The apps and games in the Microsoft Store, installed and kept up to date for you, with the files checked along the way.</p>
    <ul className="mt-8 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
      {FEATURES.map(({ icon: Icon, title, text }) => (
        <li key={title} className="fluent-card p-5">
          <span className="flex h-10 w-10 items-center justify-center rounded-md bg-primary/10 text-primary">
            <Icon className="h-5 w-5" aria-hidden="true" />
          </span>
          <h3 className="mt-4 text-[0.9375rem] font-semibold text-foreground">{title}</h3>
          <p className="mt-1.5 text-sm leading-relaxed text-muted-foreground">{text}</p>
        </li>
      ))}
    </ul>
  </section>
);

const Tour = () => (
  <section className="mt-16 sm:mt-24" aria-labelledby="screenshots-heading">
    <h2 id="screenshots-heading" className={h2}>
      A closer look
    </h2>
    <div className="mt-8 space-y-12 sm:space-y-16">
      {TOUR.map((stop, i) => (
        <figure
          key={stop.slot}
          className={`grid items-center gap-6 lg:gap-12 ${
            i % 2 === 1 ? 'lg:grid-cols-[minmax(0,1.6fr)_minmax(0,1fr)]' : 'lg:grid-cols-[minmax(0,1fr)_minmax(0,1.6fr)]'
          }`}
        >
          <figcaption className={i % 2 === 1 ? 'lg:order-last' : undefined}>
            <h3 className="text-xl font-semibold tracking-[-0.015em] text-foreground">{stop.title}</h3>
            <p className="mt-2 text-[0.9375rem] leading-relaxed text-muted-foreground">{stop.text}</p>
          </figcaption>
          <WindowFrame>
            <Screenshot slot={stop.slot} alt={stop.alt} sizes={TOUR_SIZES} />
          </WindowFrame>
        </figure>
      ))}
    </div>
  </section>
);

const Compare = () => (
  <section id="compare" className="mt-16 scroll-mt-20 sm:mt-24" aria-labelledby="compare-heading">
    <h2 id="compare-heading" className={h2}>
      DanStore and the Microsoft Store
    </h2>
    <p className={lead}>
      What each one can do, and how long the same tasks took on the same PC. Where the Microsoft Store does better, the table
      says so.
    </p>
    <div className="mt-8">
      <ComparisonTables />
    </div>
  </section>
);

const Details = () => (
  <div className="mt-16 grid gap-12 sm:mt-24 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)] lg:gap-16">
    <section aria-labelledby="requirements-heading">
      <h2 id="requirements-heading" className={h2}>
        System requirements
      </h2>
      <dl className="fluent-card mt-6 divide-y divide-border text-[0.9375rem]">
        {REQUIREMENTS.map((r) => (
          <div key={r.term} className="px-5 py-3.5">
            <dt className="text-[0.8125rem] text-muted-foreground">{r.term}</dt>
            <dd className="mt-0.5 text-foreground">{r.detail}</dd>
          </div>
        ))}
      </dl>
    </section>

    <section aria-labelledby="faq-heading">
      <h2 id="faq-heading" className={h2}>
        Questions
      </h2>
      <dl className="fluent-card mt-6 divide-y divide-border">
        {FAQS.map((f) => (
          <div key={f.q} className="px-5 py-4">
            <dt className="text-[0.9375rem] font-semibold text-foreground">{f.q}</dt>
            <dd className="mt-1.5 text-[0.9375rem] leading-relaxed text-muted-foreground [&_a]:rounded-sm [&_a]:font-medium [&_a]:text-primary [&_a]:underline-offset-4 hover:[&_a]:underline">
              {f.a}
              {f.more}
            </dd>
          </div>
        ))}
      </dl>
    </section>
  </div>
);

const GetIt = () => (
  <section
    aria-labelledby="get-heading"
    className="relative isolate mt-16 overflow-hidden rounded-2xl border border-border bg-card p-6 text-center shadow-card sm:mt-24 sm:p-10"
  >
    <div
      aria-hidden="true"
      className="pointer-events-none absolute inset-x-0 -bottom-48 -z-10 mx-auto h-80 max-w-2xl bg-[radial-gradient(closest-side,hsl(var(--primary)/0.14),transparent)]"
    />
    <LogoMark size={48} className="mx-auto" />
    <h2 id="get-heading" className="mt-4 text-2xl font-semibold tracking-[-0.02em] text-foreground sm:text-[1.75rem]">
      Get {NAME}
    </h2>
    <p className="mx-auto mt-2 max-w-md text-[0.9375rem] leading-relaxed text-muted-foreground">
      Free, for Windows 10 and 11 on Intel, AMD and Arm PCs.
    </p>
    <div className="mt-6 flex flex-col items-center justify-center gap-3 sm:flex-row">
      <Button asChild size="lg">
        <a href="#download">
          <ArrowDown aria-hidden="true" />
          Go to the download
        </a>
      </Button>
      <Button asChild size="lg" variant="outline">
        <Link to="/">
          Search the Store on the web
          <ArrowRight aria-hidden="true" />
        </Link>
      </Button>
    </div>
  </section>
);

const WindowsApp = () => (
  <PageLayout breadcrumbs={[{ name: 'Windows app', path: PATH }]} narrow={false}>
    <SEO
      title={`Download ${NAME}`}
      description="A Windows app that installs and updates Microsoft Store apps and games in one click, without a Microsoft account, straight from Microsoft’s servers."
      path={PATH}
      jsonLd={[
        breadcrumbLd([
          { name: 'Home', path: '/' },
          { name: 'Windows app', path: PATH },
        ]),
        faqLd(FAQS.map(({ q, a }) => ({ q, a }))),
      ]}
    />
    <Hero />
    <Highlights />
    <Features />
    <Tour />
    <Compare />
    <Details />
    <GetIt />
  </PageLayout>
);

export default WindowsApp;
