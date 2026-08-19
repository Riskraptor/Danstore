import { Link } from 'react-router-dom';
import { BookOpen, ArrowRight } from 'lucide-react';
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

    <ul className="mt-6 grid grid-cols-1 md:grid-cols-2 gap-4 list-none pl-0">
      {GUIDES.map((g) => (
        <li key={g.slug}>
          <Link
            to={`/guides/${g.slug}`}
            className="group block h-full rounded-xl border border-border bg-card/40 p-5 hover:border-primary/50 hover:bg-primary/5 transition-colors focus:outline-none focus:ring-2 focus:ring-ring"
          >
            <div className="flex items-center gap-2 mb-1.5">
              <BookOpen className="h-4 w-4 text-primary" aria-hidden="true" />
              <h2 className="text-sm font-semibold text-foreground">{g.title}</h2>
            </div>
            <p className="text-xs text-muted-foreground">{g.excerpt}</p>
            <span className="mt-3 inline-flex items-center gap-1 text-xs font-medium text-primary">
              Read guide <ArrowRight className="h-3 w-3 group-hover:translate-x-0.5 transition-transform" />
            </span>
          </Link>
        </li>
      ))}
    </ul>
  </PageLayout>
);

export default GuidesIndex;
