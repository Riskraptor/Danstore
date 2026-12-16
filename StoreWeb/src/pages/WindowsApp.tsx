import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import {
  AppWindow,
  ArrowDown,
  ArrowRightLeft,
  Boxes,
  FolderDown,
  Gauge,
  Info,
  LayoutList,
  Link2,
  MousePointerClick,
  PackageOpen,
  RefreshCw,
  ShieldCheck,
  SunMoon,
  type LucideIcon,
} from 'lucide-react';
import PageLayout from '@/components/PageLayout';
import { SEO, breadcrumbLd, faqLd } from '@/components/SEO';
import { WindowsDownload } from '@/components/WindowsDownload';
import { UnixDownload } from '@/components/UnixDownload';
import { LogoMark } from '@/components/Logo';
import { Screenshot, ThemedHomeScreenshot, WindowFrame } from '@/components/windows/AppScreenshot';
import { ComparisonTables } from '@/components/windows/ComparisonTables';
import { WINDOWS_COMPARISON, comparisonHighlights } from '@/content/windowsComparison';
import { SCREENSHOT_ALT, type ScreenshotSlot } from '@/content/windowsScreenshots';
import { SITE } from '@/lib/site';

const PATH = '/windows';
const NAME = `${SITE.name} for Windows`;

const KEY_POINTS = ['No Microsoft account or sign-in', 'Apps download straight from Microsoft’s servers', 'Every file is checked before it installs'];

// What the app really does. Keep this list to shipped features only.
const FEATURES: { icon: LucideIcon; title: string; text: string }[] = [
  {
    icon: MousePointerClick,
    title: 'Install without signing in',
    text: 'Install Store apps and games without a Microsoft account, straight from Microsoft’s own servers. Anything else an app needs to run installs with it.',
  },
  {
    icon: RefreshCw,
    title: 'Updates for every Store app',
    text: 'Including apps the Microsoft Store installed. Update everything at once, skip an update, check on a schedule, or let updates install by themselves.',
  },
  {
    icon: Gauge,
    title: 'Downloads you can pause',
    text: 'Pause and resume downloads, or set a speed limit. A stopped download carries on where it left off, even after a restart. Each file is checked to make sure it’s exactly the one Microsoft published before it installs.',
  },
  {
    icon: AppWindow,
    title: 'Desktop programs too',
    text: 'The desktop programs listed in the Store install as well, and most of them without asking for administrator permission.',
  },
  {
    icon: LayoutList,
    title: 'Your library',
    text: 'Store apps and desktop programs in one list you can filter and sort. Open an app, open its folder or uninstall it.',
  },
  {
    icon: Boxes,
    title: 'Starter packs',
    text: 'The Developer, Everyday, Work and Creators packs each install a set of free apps in one go.',
  },
  {
    icon: ArrowRightLeft,
    title: 'Move to a new PC',
    text: 'Save a list of the apps you have installed, then open it on your new PC to install them all again.',
  },
  {
    icon: FolderDown,
    title: 'Keep the installers',
    text: 'Save an app’s installer files to a folder instead of installing them.',
  },
  {
    icon: PackageOpen,
    title: 'Open package files',
    text: 'Double-click an app file you’ve downloaded (.msix, .appx or .msixbundle), or drag it onto the window.',
  },
  {
    icon: Link2,
    title: 'Open apps from links',
    text: 'Paste a Microsoft Store link or a product ID to go straight to the app.',
  },
  {
    icon: SunMoon,
    title: 'Light and dark',
    text: 'Follows your Windows light or dark setting, with keyboard shortcuts such as Ctrl+K to search.',
  },
  {
    icon: ShieldCheck,
    title: 'Keeps itself up to date',
    text: 'There is nothing else to install first, and it updates itself. DanStore only installs updates that really come from us.',
  },
];

// Screenshots with a few words each.
// Screenshots' alt texts are in windowsScreenshots.ts, with the version they show.
const TOUR: { slot: ScreenshotSlot; title: string; text: string }[] = [
  {
    slot: 'app-page',
    title: 'A page for every app',
    text: 'Screenshots, a description, ratings and what the app needs, with one button to install, update or open it.',
  },
  {
    slot: 'downloads-progress',
    title: 'Downloads you can follow',
    text: 'See how much is done, how fast it’s going and how long is left. Pause, resume or cancel at any time, and choose how many downloads run at once.',
  },
  {
    slot: 'updates',
    title: 'Updates for every Store app',
    text: 'DanStore finds new versions of the Store apps on your PC, including ones the Microsoft Store installed, and shows each download size first. It only offers updates your PC can install, and keeps apps up to date even while it’s closed.',
  },
];

const REQUIREMENTS: { term: string; detail: string }[] = [
  { term: 'Windows', detail: 'Windows 10 version 1809 or later, or Windows 11' },
  { term: 'Processor', detail: 'x64 (Intel or AMD) or ARM64. If you’re not sure, choose x64.' },
  { term: 'Also needed', detail: 'Nothing else to install, and no Microsoft account' },
];

// Plain-text answers feed the FAQ structured data; `more` adds on-page links.
const FAQS: { q: string; a: string; more?: ReactNode }[] = [
  {
    // The same as the first-run note under the download button.
    q: 'Why does Windows warn me the first time I run DanStore?',
    a: 'Windows may show “Windows protected your PC”, because DanStore doesn’t have a paid publisher certificate yet. Choose More info, then Run anyway. If you like, you can check the file is genuine by comparing its SHA-256 code with the one under Verify download.',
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
    a: 'Yes, the desktop programs listed in the Store. Most of them install without asking for administrator permission.',
  },
  {
    q: 'How is it different from the DanStore website?',
    a: 'The website lists the package files Microsoft publishes for an app, for you to download and install yourself. The Windows app does the whole job: it downloads and checks each app, installs it with everything it needs, and keeps it up to date.',
  },
  {
    q: 'Is there DanStore for Linux or a Mac?',
    a: 'Yes. DanStore for Linux and macOS installs and updates apps from Flathub, Homebrew and the maker’s own apps, all in one place. Microsoft Store apps install only on Windows.',
    more: (
      <>
        {' '}
        <a href="#linux">Download for Linux</a> or <a href="#macos">for macOS</a>.
      </>
    ),
  },
  {
    q: 'Is DanStore made by Microsoft?',
    a: `No. ${SITE.independence}`,
  },
];

// Fluent's type ramp: subtitle 20/28 for sections, body 14/20 for text.
const section = 'mt-12 sm:mt-16';
const h2 = 'text-subtitle font-semibold text-foreground';
const lead = 'mt-1 max-w-2xl text-body text-muted-foreground';
const textLink = 'rounded-sm text-primary-text underline-offset-4 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring';

const HERO_SIZES = '(min-width: 1280px) 760px, (min-width: 1024px) calc(100vw - 30rem), calc(100vw - 2rem)';
const TOUR_SIZES = '(min-width: 1280px) 740px, (min-width: 1024px) 60vw, calc(100vw - 2rem)';

/** The app's own listing, laid out like a Store app page: icon, name, the download, and a screenshot. */
const Hero = () => (
  <section aria-labelledby="windows-heading" className="grid gap-8 lg:grid-cols-[minmax(0,26rem)_minmax(0,1fr)] lg:gap-10">
    <div>
      <div className="flex items-center gap-4">
        <LogoMark size={64} />
        <div className="min-w-0">
          <h1 id="windows-heading" className="text-title text-foreground">
            {NAME}
          </h1>
          <p className="text-body text-muted-foreground">Free · Windows 10 and 11</p>
        </div>
      </div>
      <p className="mt-5 text-body text-foreground">
        A free app for installing Microsoft Store apps and games without the Store app or a Microsoft account. It also keeps the
        Store apps on your PC up to date.
      </p>
      <ul className="mt-3 space-y-1 text-body text-muted-foreground">
        {KEY_POINTS.map((point) => (
          <li key={point}>{point}</li>
        ))}
      </ul>
      <div id="download" className="mt-6 scroll-mt-24">
        <WindowsDownload />
      </div>
      <p className="mt-3 flex gap-2 text-caption text-muted-foreground">
        <Info className="h-4 w-4 shrink-0" aria-hidden="true" />
        <span>
          Windows may warn you the first time you run it, because DanStore doesn’t have a paid publisher certificate yet.
          Choose <strong className="font-semibold text-foreground">More info</strong>, then{' '}
          <strong className="font-semibold text-foreground">Run anyway</strong>. If you like, you can check the file is
          genuine by comparing its SHA-256 code with the one under Verify download.
        </span>
      </p>
      <p className="mt-3 text-caption text-muted-foreground">
        Also for{' '}
        <a href="#linux" className={textLink}>
          Linux
        </a>{' '}
        and{' '}
        <a href="#macos" className={textLink}>
          macOS
        </a>
        .
      </p>
    </div>
    <WindowFrame className="self-start">
      <ThemedHomeScreenshot sizes={HERO_SIZES} priority />
    </WindowFrame>
  </section>
);

/** DanStore for Linux and macOS: their downloads, from each system's own signed latest.json. */
const OtherSystems = () => (
  <section className={section} aria-labelledby="other-systems-heading">
    <h2 id="other-systems-heading" className={h2}>
      Also for Linux and macOS
    </h2>
    <p className={lead}>
      The same store on Linux and Mac: apps from Flathub, Homebrew and the maker’s own apps, installed and kept up to date in
      one place. Microsoft Store apps install only on Windows.
    </p>
    <div className="mt-4 grid gap-4 lg:grid-cols-2">
      <UnixDownload system="linux" />
      <UnixDownload system="macos" />
    </div>
  </section>
);

/** The measured results, as plain sentences. */
const Results = () => {
  const highlights = comparisonHighlights();
  if (highlights.length === 0) return null;
  return (
    <section className={section} aria-labelledby="results-heading">
      <h2 id="results-heading" className={h2}>
        In our side-by-side tests
      </h2>
      <p className={lead}>We timed DanStore and the Microsoft Store doing the same things on the same PC and connection.</p>
      <ul className="fluent-card mt-4 divide-y divide-divider">
        {highlights.map((h) => (
          <li key={h.id} className="px-4 py-3 text-body">
            <span className="font-semibold text-foreground">{h.value}</span> <span className="text-foreground">{h.label}.</span>{' '}
            <span className="text-muted-foreground">{h.versus}</span>
          </li>
        ))}
      </ul>
      {WINDOWS_COMPARISON.awaitingNewMeasurements && (
        <p className="mt-2 text-caption text-muted-foreground">Results for DanStore {WINDOWS_COMPARISON.danStoreVersion}.</p>
      )}
      <a href="#compare" className={`${textLink} mt-3 inline-flex items-center gap-1 text-body`}>
        Every result, including where DanStore is behind
        <ArrowDown className="h-3.5 w-3.5" aria-hidden="true" />
      </a>
    </section>
  );
};

/** Each feature as a Windows 11 settings card: icon, name and a line or two. */
const Features = () => (
  <section className={section} aria-labelledby="features-heading">
    <h2 id="features-heading" className={h2}>
      What it does
    </h2>
    <p className={lead}>The apps and games in the Microsoft Store, installed and kept up to date for you, with the files checked along the way.</p>
    <ul className="mt-4 grid gap-2 sm:grid-cols-2 xl:grid-cols-3">
      {FEATURES.map(({ icon: Icon, title, text }) => (
        <li key={title} className="fluent-card flex gap-3.5 p-4">
          <Icon className="mt-0.5 h-5 w-5 shrink-0 text-foreground" strokeWidth={1.75} aria-hidden="true" />
          <div className="min-w-0">
            <h3 className="text-body font-semibold text-foreground">{title}</h3>
            <p className="mt-0.5 text-body text-muted-foreground">{text}</p>
          </div>
        </li>
      ))}
    </ul>
  </section>
);

const Tour = () => (
  <section className={section} aria-labelledby="screenshots-heading">
    <h2 id="screenshots-heading" className={h2}>
      A closer look
    </h2>
    <div className="mt-4 space-y-8">
      {TOUR.map((stop) => (
        <figure key={stop.slot} className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.65fr)] lg:gap-10">
          <figcaption>
            <h3 className="text-body font-semibold text-foreground">{stop.title}</h3>
            <p className="mt-1 text-body text-muted-foreground">{stop.text}</p>
          </figcaption>
          <WindowFrame>
            <Screenshot slot={stop.slot} alt={SCREENSHOT_ALT[stop.slot]} sizes={TOUR_SIZES} />
          </WindowFrame>
        </figure>
      ))}
    </div>
  </section>
);

const Compare = () => (
  <section id="compare" className={`${section} scroll-mt-20`} aria-labelledby="compare-heading">
    <h2 id="compare-heading" className={h2}>
      DanStore and the Microsoft Store
    </h2>
    <p className={lead}>
      What each one can do, and how long the same tasks took on the same PC. Where the Microsoft Store does better, the table
      says so.
    </p>
    <div className="mt-4">
      <ComparisonTables />
    </div>
  </section>
);

const Details = () => (
  <div className={`${section} grid gap-12 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)] lg:gap-10`}>
    <section aria-labelledby="requirements-heading">
      <h2 id="requirements-heading" className={h2}>
        System requirements
      </h2>
      <dl className="fluent-card mt-4 divide-y divide-divider text-body">
        {REQUIREMENTS.map((r) => (
          <div key={r.term} className="px-4 py-3">
            <dt className="text-caption text-muted-foreground">{r.term}</dt>
            <dd className="mt-0.5 text-foreground">{r.detail}</dd>
          </div>
        ))}
      </dl>
    </section>

    <section aria-labelledby="faq-heading">
      <h2 id="faq-heading" className={h2}>
        Questions
      </h2>
      <dl className="fluent-card mt-4 divide-y divide-divider">
        {FAQS.map((f) => (
          <div key={f.q} className="px-4 py-3.5">
            <dt className="text-body font-semibold text-foreground">{f.q}</dt>
            <dd className="mt-1 text-body text-muted-foreground [&_a]:rounded-sm [&_a]:text-primary-text [&_a]:underline-offset-4 hover:[&_a]:underline">
              {f.a}
              {f.more}
            </dd>
          </div>
        ))}
      </dl>
    </section>
  </div>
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
    <OtherSystems />
    <Results />
    <Features />
    <Tour />
    <Compare />
    <Details />
  </PageLayout>
);

export default WindowsApp;
