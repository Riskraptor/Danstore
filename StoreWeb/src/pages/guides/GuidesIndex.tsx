import { Link } from 'react-router-dom';
import { BookOpen, ArrowRight, Sparkles } from 'lucide-react';
import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { GUIDES } from '@/content/guides';
import { absoluteUrl } from '@/lib/site';

const itemListLd = {
  '@context': 'https://schema.org',
  '@type': 'ItemList',
  name: 'DanStore Windows app & packaging guides',
  itemListElement: GUIDES.map((g, i) => ({
    '@type': 'ListItem',
    position: i + 1,
    url: absoluteUrl(`/guides/${g.slug}`),
    name: g.title,
  })),
};

const [featured, ...rest] = GUIDES;

const GuidesIndex = () => (
  <PageLayout narrow={false} breadcrumbs={[{ name: 'Guides', path: '/guides' }]}>
    <SEO
      title="Windows App & Packaging Guides"
      description="Practical guides on Windows app packaging and the Microsoft Store — MSIX and APPX, Product IDs, app architectures, and more."
      path="/guides"
      jsonLd={[breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Guides', path: '/guides' }]), itemListLd]}
    />
    <Prose>
      <h1>Guides</h1>
      <p>
        Clear, practical explainers on Windows application packaging and the Microsoft Store —
        written to help you understand package formats, identifiers, and architectures.
      </p>
    </Prose>

    {/* Featured guide — the first entry gets prominence; the rest stay compact
        so the whole set is still scannable in one screen. */}
    {featured && (
      <Link
        to={`/guides/${featured.slug}`}
        className="group mt-6 block rounded-xl border border-primary/30 bg-gradient-to-br from-primary/10 to-accent/5 p-5 sm:p-6 transition-colors hover:border-primary/60 focus:outline-none focus-visible:ring-2 focus-visible:ring-ring"
      >
        <div className="flex items-center gap-2">
          <span className="inline-flex items-center gap-1.5 rounded-full bg-primary/20 px-2.5 py-0.5 text-[10px] font-semibold uppercase tracking-wide text-primary">
            <Sparkles className="h-3 w-3" aria-hidden="true" />
            Start here
          </span>
          <span className="text-[11px] text-muted-foreground">Updated {featured.updated}</span>
        </div>
        <h2 className="mt-2.5 text-lg sm:text-xl font-bold text-foreground">{featured.title}</h2>
        <p className="mt-1.5 max-w-2xl text-sm text-muted-foreground">{featured.description}</p>
        <span className="mt-3 inline-flex items-center gap-1 text-sm font-medium text-primary">
          Read guide
          <ArrowRight className="h-3.5 w-3.5 transition-transform group-hover:translate-x-0.5" aria-hidden="true" />
        </span>
      </Link>
    )}

    {rest.length > 0 && (
      <ul className="mt-4 grid grid-cols-1 md:grid-cols-3 gap-4 list-none pl-0">
        {rest.map((g) => (
          <li key={g.slug}>
            <Link
              to={`/guides/${g.slug}`}
              className="group flex h-full flex-col rounded-xl border border-border bg-card/40 p-4 hover:border-primary/50 hover:bg-primary/5 transition-colors focus:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            >
              <div className="flex items-start gap-2">
                <BookOpen className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
                <h2 className="text-sm font-semibold text-foreground">{g.title}</h2>
              </div>
              <p className="mt-1.5 text-xs text-muted-foreground">{g.excerpt}</p>
              <span className="mt-auto pt-3 inline-flex items-center gap-1 text-xs font-medium text-primary">
                Read guide
                <ArrowRight className="h-3 w-3 transition-transform group-hover:translate-x-0.5" aria-hidden="true" />
              </span>
            </Link>
          </li>
        ))}
      </ul>
    )}
  </PageLayout>
);

export default GuidesIndex;
