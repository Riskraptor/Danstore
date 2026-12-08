import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import {
  AppWindow,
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
  SunMoon,
  Zap,
  type LucideIcon,
} from 'lucide-react';
import PageLayout from '@/components/PageLayout';
import { SEO, breadcrumbLd, faqLd } from '@/components/SEO';
import { WindowsDownload } from '@/components/WindowsDownload';
import { useTheme } from '@/contexts/ThemeContext';
import { SITE } from '@/lib/site';

const PATH = '/windows';
const NAME = `${SITE.name} for Windows`;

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
    title: 'Small and fast',
    text: 'A native program compiled ahead of time, so there is no .NET runtime to install. It keeps itself up to date.',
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

const SHOTS = '/screenshots/windows';
const srcSet = (name: string) => `${SHOTS}/${name}-640.webp 640w, ${SHOTS}/${name}.webp 1280w`;

/**
 * The app's home page, in the theme the visitor sees the site in. With the
 * theme left to the system (and while the page is rendered at build time)
 * the browser picks the matching picture itself.
 */
const HeroShot = () => {
  const { theme } = useTheme();
  const sizes = '(min-width: 1280px) 760px, (min-width: 1024px) 58vw, 100vw';
  const img = (name: 'home-light' | 'home-dark') => (
    <img
      src={`${SHOTS}/${name}.webp`}
      srcSet={srcSet(name)}
      sizes={sizes}
      width={1280}
      height={820}
      decoding="async"
      alt={`The ${NAME} home page in the ${name === 'home-dark' ? 'dark' : 'light'} theme, with a featured app, starter packs and must-have free apps`}
      className="block h-auto w-full"
    />
  );
  return (
    <div className="overflow-hidden rounded-lg border border-border bg-muted shadow-lg shadow-foreground/5">
      {theme === 'dark' ? (
        img('home-dark')
      ) : theme === 'light' ? (
        img('home-light')
      ) : (
        <picture>
          <source media="(prefers-color-scheme: dark)" srcSet={srcSet('home-dark')} sizes={sizes} />
          {img('home-light')}
        </picture>
      )}
    </div>
  );
};

const GALLERY = [
  {
    name: 'app-page',
    alt: 'Windows Terminal’s page in DanStore for Windows, with Update and Open buttons, its rating, screenshots and description',
    caption: 'Every app has a page with its screenshots and details. Install, update or open it from there.',
  },
  {
    name: 'updates',
    alt: 'The Updates page listing eight Store apps with new versions and their download sizes, with an Update all button',
    caption: 'Updates for every Store app on the PC, including ones the Microsoft Store installed.',
  },
];

const sectionHeading = 'text-xl font-semibold tracking-[-0.015em] text-foreground sm:text-2xl';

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

    <div className="grid gap-10 lg:grid-cols-[minmax(0,26rem)_minmax(0,1fr)] lg:items-center lg:gap-12">
      <div>
        <p className="text-sm font-medium text-primary">Desktop app for Windows 10 and 11</p>
        <h1 className="mt-2 text-[2rem] font-semibold leading-[1.1] tracking-[-0.025em] text-foreground sm:text-[2.5rem]">{NAME}</h1>
        <p className="mt-4 text-base leading-relaxed text-muted-foreground sm:text-[1.0625rem]">
          An alternative Microsoft Store app. Install Store apps and games in one click, without a Microsoft account, and
          keep every Store app on your PC up to date. Apps download straight from Microsoft’s servers.
        </p>
        <div className="mt-7">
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
      <HeroShot />
    </div>

    <section className="mt-16 sm:mt-20" aria-labelledby="features-heading">
      <h2 id="features-heading" className={sectionHeading}>
        What it does
      </h2>
      <p className="mt-2 max-w-2xl text-[0.9375rem] leading-relaxed text-muted-foreground">
        The apps and games in the Microsoft Store, installed and kept up to date for you, with the files checked along the way.
      </p>
      <ul className="mt-8 grid gap-x-10 gap-y-8 sm:grid-cols-2 lg:grid-cols-3">
        {FEATURES.map(({ icon: Icon, title, text }) => (
          <li key={title} className="flex gap-3.5">
            <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-md bg-primary/10 text-primary">
              <Icon className="h-[18px] w-[18px]" aria-hidden="true" />
            </span>
            <div>
              <h3 className="text-[0.9375rem] font-medium text-foreground">{title}</h3>
              <p className="mt-1 text-sm leading-relaxed text-muted-foreground">{text}</p>
            </div>
          </li>
        ))}
      </ul>
    </section>

    <section className="mt-16 sm:mt-20" aria-labelledby="screenshots-heading">
      <h2 id="screenshots-heading" className={sectionHeading}>
        A closer look
      </h2>
      <div className="mt-6 grid gap-6 md:grid-cols-2">
        {GALLERY.map((shot) => (
          <figure key={shot.name}>
            <div className="overflow-hidden rounded-lg border border-border bg-muted shadow-sm">
              <img
                src={`${SHOTS}/${shot.name}.webp`}
                srcSet={srcSet(shot.name)}
                sizes="(min-width: 1280px) 600px, (min-width: 768px) 50vw, 100vw"
                width={1280}
                height={820}
                loading="lazy"
                decoding="async"
                alt={shot.alt}
                className="block h-auto w-full"
              />
            </div>
            <figcaption className="mt-3 text-sm leading-relaxed text-muted-foreground">{shot.caption}</figcaption>
          </figure>
        ))}
      </div>
    </section>

    <div className="mt-16 grid gap-12 sm:mt-20 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)] lg:gap-16">
      <section aria-labelledby="requirements-heading">
        <h2 id="requirements-heading" className={sectionHeading}>
          System requirements
        </h2>
        <dl className="mt-4 divide-y divide-border border-y border-border text-[0.9375rem]">
          {REQUIREMENTS.map((r) => (
            <div key={r.term} className="py-3">
              <dt className="text-[0.8125rem] text-muted-foreground">{r.term}</dt>
              <dd className="mt-0.5 text-foreground">{r.detail}</dd>
            </div>
          ))}
        </dl>
      </section>

      <section aria-labelledby="faq-heading">
        <h2 id="faq-heading" className={sectionHeading}>
          Questions
        </h2>
        <dl className="mt-4 divide-y divide-border border-y border-border">
          {FAQS.map((f) => (
            <div key={f.q} className="py-4">
              <dt className="text-[0.9375rem] font-medium text-foreground">{f.q}</dt>
              <dd className="mt-1.5 text-[0.9375rem] leading-relaxed text-muted-foreground [&_a]:font-medium [&_a]:text-primary [&_a]:underline-offset-4 hover:[&_a]:underline">
                {f.a}
                {f.more}
              </dd>
            </div>
          ))}
        </dl>
      </section>
    </div>
  </PageLayout>
);

export default WindowsApp;
