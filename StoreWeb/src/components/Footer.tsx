import { Link } from 'react-router-dom';
import { useDonation } from '@/contexts/DonationContext';
import { SITE } from '@/lib/site';
import { GUIDES } from '@/content/guides';
import { PAGE_UPDATED } from '@/content/pageDates';
import { useHydrated } from '@/lib/hydration';
import { LogoMark } from './Logo';

// Pages rendered at build time can't know the year they are read in: they
// show the year of the newest page, and the current year once React starts.
const CONTENT_YEAR = Math.max(...[...Object.values(PAGE_UPDATED), ...GUIDES.map((g) => g.updated)].map((d) => Number(d.slice(0, 4))));

// The guides most visitors need; the rest are a click away.
const FOOTER_GUIDES = ['what-is-msix', 'install-msix-powershell', 'fix-app-package-install-errors', 'find-microsoft-store-product-id', 'x64-vs-arm64'];

const COLUMNS: { title: string; links: { label: string; to: string }[] }[] = [
  {
    title: 'Tools',
    links: [
      { label: 'Search apps', to: '/' },
      { label: 'Package files', to: '/packages' },
      { label: 'App details', to: '/query' },
      { label: 'ID converter', to: '/convert' },
      { label: 'Windows app', to: '/windows' },
    ],
  },
  {
    title: 'Guides',
    links: [
      ...GUIDES.filter((g) => FOOTER_GUIDES.includes(g.slug)).map((g) => ({ label: g.shortTitle, to: `/guides/${g.slug}` })),
      { label: `All ${GUIDES.length} guides`, to: '/guides' },
    ],
  },
  {
    title: 'DanStore',
    links: [
      { label: 'About', to: '/about' },
      { label: 'Contact', to: '/contact' },
      { label: 'Send feedback', to: '/feedback' },
      { label: 'Support the project', to: '/donate' },
    ],
  },
];

const LEGAL = [
  { label: 'Privacy Policy', to: '/privacy' },
  { label: 'Terms of Use', to: '/terms' },
  { label: 'Disclaimer', to: '/disclaimer' },
  { label: 'Copyright / DMCA', to: '/copyright' },
  { label: 'Affiliate Disclosure', to: '/affiliate-disclosure' },
];

const linkClass = 'text-muted-foreground transition-colors hover:text-foreground';

const Footer = () => {
  const { openDonation } = useDonation();
  const year = useHydrated() ? new Date().getFullYear() : CONTENT_YEAR;

  return (
    <footer className="mt-auto border-t border-divider bg-layer">
      <div className="container py-10 sm:py-12">
        <div className="grid gap-10 md:grid-cols-[minmax(0,1.4fr)_repeat(3,minmax(0,1fr))]">
          <div className="max-w-xs">
            <div className="flex items-center gap-2">
              <LogoMark size={22} />
              <span className="font-semibold">{SITE.name}</span>
            </div>
            <p className="mt-3 text-body text-muted-foreground">
              A free tool for finding Microsoft Store apps and the package files behind them. Built and run by {SITE.author}.
            </p>
            <button
              type="button"
              onClick={() => openDonation()}
              className="mt-3 rounded-sm text-sm text-primary-text underline-offset-4 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            >
              Support this project
            </button>
          </div>

          <div className="grid grid-cols-2 gap-8 sm:grid-cols-3 md:col-span-3">
            {COLUMNS.map((column) => (
              <div key={column.title}>
                <h2 className="text-sm font-semibold text-foreground">{column.title}</h2>
                <ul className="mt-3 space-y-2 text-sm">
                  {column.links.map((link) => (
                    <li key={link.to}>
                      <Link to={link.to} className={linkClass}>
                        {link.label}
                      </Link>
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </div>
        </div>

        <div className="mt-10 border-t border-divider pt-6">
          <ul className="flex flex-wrap gap-x-5 gap-y-2 text-caption">
            {LEGAL.map((link) => (
              <li key={link.to}>
                <Link to={link.to} className={linkClass}>
                  {link.label}
                </Link>
              </li>
            ))}
          </ul>
          {/* Microsoft independence statement: required wherever affiliation
              could be implied. */}
          <p className="mt-4 max-w-3xl text-caption text-muted-foreground">{SITE.independence}</p>
          <div className="mt-4 flex flex-col gap-2 text-caption text-muted-foreground sm:flex-row sm:items-center sm:justify-between">
            <span>© {year} {SITE.name}</span>
            <a href={SITE.whatsappUrl} target="_blank" rel="noopener noreferrer" className={linkClass}>
              Contact on WhatsApp
            </a>
          </div>
        </div>
      </div>
    </footer>
  );
};

export default Footer;
