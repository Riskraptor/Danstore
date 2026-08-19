import { Heart, Zap } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useDonation } from '@/contexts/DonationContext';
import { SITE } from '@/lib/site';

const toolLinks = [
  { label: 'Search apps', to: '/' },
  { label: 'Package lookup', to: '/packages' },
  { label: 'Product query', to: '/query' },
  { label: 'ID converter', to: '/convert' },
];

const guideLinks = [
  { label: 'All guides', to: '/guides' },
  { label: 'What is an MSIX file?', to: '/guides/what-is-msix' },
  { label: 'APPX vs MSIX', to: '/guides/appx-vs-msix' },
  { label: 'Find a Product ID', to: '/guides/find-microsoft-store-product-id' },
];

const companyLinks = [
  { label: 'About', to: '/about' },
  { label: 'Contact', to: '/contact' },
  { label: 'Privacy Policy', to: '/privacy' },
  { label: 'Terms of Use', to: '/terms' },
  { label: 'Disclaimer', to: '/disclaimer' },
  { label: 'Copyright / DMCA', to: '/copyright' },
  { label: 'Affiliate Disclosure', to: '/affiliate-disclosure' },
];

const Column = ({ title, links }: { title: string; links: { label: string; to: string }[] }) => (
  <div>
    <h2 className="text-xs font-semibold uppercase tracking-wide text-foreground mb-2">{title}</h2>
    <ul className="space-y-1.5">
      {links.map((l) => (
        <li key={l.to + l.label}>
          <Link to={l.to} className="text-xs text-muted-foreground hover:text-primary hover:underline">
            {l.label}
          </Link>
        </li>
      ))}
    </ul>
  </div>
);

const Footer = () => {
  const { openDonation } = useDonation();

  return (
    <footer className="border-t border-border bg-card/50 mt-auto">
      <div className="container py-8">
        <div className="grid grid-cols-2 md:grid-cols-4 gap-6">
          <div className="col-span-2 md:col-span-1">
            <div className="flex items-center gap-1.5 mb-2">
              <Zap className="h-4 w-4 text-accent" />
              <span className="font-bold text-primary">{SITE.name}</span>
            </div>
            <p className="text-xs text-muted-foreground leading-relaxed">
              An independent Windows app discovery and package-information platform. Explore apps,
              inspect package details, and reach official sources.
            </p>
            <button
              onClick={() => openDonation('footer')}
              className="mt-3 inline-flex items-center gap-1.5 px-3 py-1.5 rounded-full border border-destructive/30 bg-destructive/10 hover:bg-destructive/15 hover:border-destructive/60 transition-all text-destructive text-xs font-medium touch-target no-tap-zoom group focus:outline-none focus:ring-2 focus:ring-ring focus:ring-offset-2 focus:ring-offset-background"
              title="Support DanStore"
            >
              <Heart className="h-3.5 w-3.5 group-hover:scale-110 transition-transform" />
              <span>Support this project</span>
            </button>
          </div>

          <Column title="Tools" links={toolLinks} />
          <Column title="Guides" links={guideLinks} />
          <Column title="Company" links={companyLinks} />
        </div>

        {/* Microsoft independence statement — required wherever affiliation
            could be implied. */}
        <p className="mt-8 pt-4 border-t border-border/60 text-[11px] leading-relaxed text-muted-foreground">
          {SITE.independence}
        </p>

        <div className="mt-3 flex flex-col sm:flex-row items-center justify-between gap-2 text-[11px] text-muted-foreground">
          <span>© {SITE.since} {SITE.name}. Built by {SITE.author}.</span>
          <a
            href={SITE.whatsappUrl}
            target="_blank"
            rel="noopener noreferrer"
            className="hover:text-primary hover:underline"
          >
            Contact via WhatsApp
          </a>
        </div>
      </div>
    </footer>
  );
};

export default Footer;
