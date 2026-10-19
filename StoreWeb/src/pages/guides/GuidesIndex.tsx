import { Link } from 'react-router-dom';
import { ArrowRight } from 'lucide-react';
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

const GuidesIndex = () => (
  <PageLayout breadcrumbs={[{ name: 'Guides', path: '/guides' }]}>
    <SEO
      title="Windows App & Packaging Guides"
      description="Short guides to Windows app packages and Microsoft Store identifiers: MSIX and APPX, Product IDs, and x64 versus ARM64 builds."
      path="/guides"
      jsonLd={[breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Guides', path: '/guides' }]), itemListLd]}
    />
    <Prose>
      <h1>Guides</h1>
      <p>
        Short explainers on Windows app packages and Microsoft Store identifiers: what the file types are, which
        build your PC needs, and how to find an app’s ID.
      </p>
    </Prose>

    {/* The first guide is the one to read first; the rest follow in order. */}
    <ul className="mt-8 divide-y divide-border border-y border-border">
      {GUIDES.map((g, i) => (
        <li key={g.slug}>
          <Link
            to={`/guides/${g.slug}`}
            className="group block py-6 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring sm:grid sm:grid-cols-[150px_minmax(0,1fr)] sm:gap-6"
          >
            <div className="mb-2 flex gap-3 text-[13px] text-muted-foreground sm:mb-0 sm:block sm:pt-1">
              {i === 0 && <span className="font-medium text-primary sm:block">Start here</span>}
              <span className="sm:mt-1 sm:block">Updated {g.updated}</span>
            </div>
            <div>
              <h2 className="text-lg font-semibold tracking-[-0.015em] text-foreground transition-colors group-hover:text-primary">{g.title}</h2>
              <p className="mt-1.5 text-[15px] leading-relaxed text-muted-foreground">{i === 0 ? g.description : g.excerpt}</p>
              <span className="mt-3 inline-flex items-center gap-1 text-sm font-medium text-primary">
                Read guide
                <ArrowRight className="h-3.5 w-3.5 transition-transform group-hover:translate-x-0.5" aria-hidden="true" />
              </span>
            </div>
          </Link>
        </li>
      ))}
    </ul>
  </PageLayout>
);

export default GuidesIndex;
