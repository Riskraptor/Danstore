import { useParams, Navigate, Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import AdSlot from '@/components/AdSlot';
import { SEO, breadcrumbLd, faqLd } from '@/components/SEO';
import { getGuide, GUIDES } from '@/content/guides';

const GuidePage = () => {
  const { slug } = useParams();
  const guide = getGuide(slug);

  // Unknown slug → let the app's 404 handle it (keeps sitemap honest).
  if (!guide) return <Navigate to="/404" replace />;

  const related = GUIDES.filter((g) => g.slug !== guide.slug).slice(0, 3);

  const jsonLd = [
    breadcrumbLd([
      { name: 'Home', path: '/' },
      { name: 'Guides', path: '/guides' },
      { name: guide.title, path: `/guides/${guide.slug}` },
    ]),
    ...(guide.faqs && guide.faqs.length ? [faqLd(guide.faqs)] : []),
  ];

  return (
    <PageLayout
      breadcrumbs={[
        { name: 'Guides', path: '/guides' },
        { name: guide.title, path: `/guides/${guide.slug}` },
      ]}
    >
      <SEO title={guide.title} description={guide.description} path={`/guides/${guide.slug}`} type="article" jsonLd={jsonLd} />

      <Prose>{guide.body}</Prose>

      <p className="mt-4 text-xs text-muted-foreground">Last updated: {guide.updated}</p>

      {guide.faqs && guide.faqs.length > 0 && (
        <section className="mt-10" aria-labelledby="faq-heading">
          <h2 id="faq-heading" className="text-lg font-semibold text-foreground mb-3">
            Frequently asked questions
          </h2>
          <dl className="space-y-4">
            {guide.faqs.map((f) => (
              <div key={f.q} className="rounded-xl border border-border bg-card/40 p-4">
                <dt className="text-sm font-semibold text-foreground">{f.q}</dt>
                <dd className="mt-1 text-sm text-muted-foreground">{f.a}</dd>
              </div>
            ))}
          </dl>
        </section>
      )}

      <AdSlot placement="in-article" />

      <section className="mt-8" aria-labelledby="related-heading">
        <h2 id="related-heading" className="text-sm font-semibold text-foreground mb-2">
          Related guides
        </h2>
        <ul className="flex flex-wrap gap-2">
          {related.map((g) => (
            <li key={g.slug}>
              <Link
                to={`/guides/${g.slug}`}
                className="inline-block rounded-full border border-border px-3 py-1 text-xs text-muted-foreground hover:border-primary/50 hover:text-primary transition-colors"
              >
                {g.title}
              </Link>
            </li>
          ))}
        </ul>
      </section>
    </PageLayout>
  );
};

export default GuidePage;
