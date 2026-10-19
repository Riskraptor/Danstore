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

      <p className="mt-6 text-[13px] text-muted-foreground">Last updated {guide.updated}</p>

      {guide.faqs && guide.faqs.length > 0 && (
        <section className="mt-12 max-w-[68ch]" aria-labelledby="faq-heading">
          <h2 id="faq-heading" className="text-xl font-semibold tracking-[-0.015em] text-foreground">
            Frequently asked questions
          </h2>
          <dl className="mt-4 divide-y divide-border border-y border-border">
            {guide.faqs.map((f) => (
              <div key={f.q} className="py-4">
                <dt className="text-[15px] font-medium text-foreground">{f.q}</dt>
                <dd className="mt-1.5 text-[15px] leading-relaxed text-muted-foreground">{f.a}</dd>
              </div>
            ))}
          </dl>
        </section>
      )}

      <AdSlot placement="in-article" />

      <section className="mt-12" aria-labelledby="related-heading">
        <h2 id="related-heading" className="text-sm font-semibold text-foreground">
          More guides
        </h2>
        <ul className="mt-3 grid gap-3 sm:grid-cols-3">
          {related.map((g) => (
            <li key={g.slug}>
              <Link
                to={`/guides/${g.slug}`}
                className="block h-full rounded-lg border border-border p-4 text-sm font-medium text-foreground transition-colors hover:border-foreground/20 hover:text-primary"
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
