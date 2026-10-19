import { Helmet } from 'react-helmet-async';
import { SITE, absoluteUrl } from '@/lib/site';

interface SEOProps {
  /** Page-specific title. Rendered as "<title> | DanStore" unless it already contains DanStore. */
  title?: string;
  description?: string;
  /** Path portion of the canonical URL, e.g. "/guides". Defaults to the site root. */
  path?: string;
  /** When true, emit a noindex robots directive (utility/duplicate pages). */
  noindex?: boolean;
  /** Optional extra JSON-LD graph nodes. MUST be truthful and supported by page content. */
  jsonLd?: Record<string, unknown> | Record<string, unknown>[];
  /** og:type override (default "website"). */
  type?: string;
  /** Absolute https URL for og:image / twitter:image (default: the site's share card). */
  image?: string;
  /**
   * Emit the site-wide WebSite + Organization schema. Set this only on the
   * single global instance so page-level <SEO> usages don't duplicate it.
   */
  includeSiteSchema?: boolean;
}

// Truthful, site-wide structured data. Deliberately contains NO ratings,
// reviews, or download counts: DanStore does not collect them, and
// fabricating them violates Google's structured-data policies.
const websiteSchema = {
  '@context': 'https://schema.org',
  '@type': 'WebSite',
  name: SITE.name,
  url: `${SITE.url}/`,
  description: SITE.description,
  inLanguage: 'en',
  potentialAction: {
    '@type': 'SearchAction',
    target: {
      '@type': 'EntryPoint',
      urlTemplate: `${SITE.url}/?q={search_term_string}`,
    },
    'query-input': 'required name=search_term_string',
  },
};

const organizationSchema = {
  '@context': 'https://schema.org',
  '@type': 'Organization',
  name: SITE.name,
  url: `${SITE.url}/`,
  logo: `${SITE.url}/pwa-512x512.png`,
  founder: { '@type': 'Person', name: SITE.author },
  disclaimer: SITE.independence,
};

export const SEO = ({ title, description, path = '', noindex = false, jsonLd, type = 'website', image: pageImage, includeSiteSchema = false }: SEOProps) => {
  const fullTitle = !title
    ? `${SITE.tagline} | ${SITE.name}`
    : title.includes(SITE.name)
      ? title
      : `${title} | ${SITE.name}`;
  const desc = description || SITE.description;
  const canonical = absoluteUrl(path);
  const image = pageImage || `${SITE.url}/og-image.png`;

  const extra = jsonLd ? (Array.isArray(jsonLd) ? jsonLd : [jsonLd]) : [];

  return (
    <Helmet>
      <title>{fullTitle}</title>
      <meta name="description" content={desc} />
      <meta name="author" content={SITE.author} />
      <meta name="application-name" content={SITE.name} />
      <meta name="robots" content={noindex ? 'noindex, follow' : 'index, follow'} />
      <link rel="canonical" href={canonical} />

      {/* Open Graph */}
      <meta property="og:site_name" content={SITE.name} />
      <meta property="og:title" content={fullTitle} />
      <meta property="og:description" content={desc} />
      <meta property="og:url" content={canonical} />
      <meta property="og:type" content={type} />
      <meta property="og:image" content={image} />
      <meta property="og:locale" content="en_US" />

      {/* Twitter */}
      {/* App icons are square: a large card would crop them. */}
      <meta name="twitter:card" content={pageImage ? 'summary' : 'summary_large_image'} />
      <meta name="twitter:title" content={fullTitle} />
      <meta name="twitter:description" content={desc} />
      <meta name="twitter:image" content={image} />

      <link rel="manifest" href="/manifest.webmanifest" crossOrigin="use-credentials" />

      {/* Site-wide structured data (truthful; no fabricated ratings/reviews).
          Emitted once from the global instance to avoid duplication. */}
      {includeSiteSchema && (
        <script type="application/ld+json">{JSON.stringify(websiteSchema)}</script>
      )}
      {includeSiteSchema && (
        <script type="application/ld+json">{JSON.stringify(organizationSchema)}</script>
      )}
      {extra.map((node, i) => (
        <script key={i} type="application/ld+json">{JSON.stringify(node)}</script>
      ))}
    </Helmet>
  );
};

/** Helper to build a truthful BreadcrumbList JSON-LD node. */
export const breadcrumbLd = (items: { name: string; path: string }[]) => ({
  '@context': 'https://schema.org',
  '@type': 'BreadcrumbList',
  itemListElement: items.map((it, i) => ({
    '@type': 'ListItem',
    position: i + 1,
    name: it.name,
    item: absoluteUrl(it.path),
  })),
});

/** Helper to build a FAQPage JSON-LD node from real Q&A on the page. */
export const faqLd = (faqs: { q: string; a: string }[]) => ({
  '@context': 'https://schema.org',
  '@type': 'FAQPage',
  mainEntity: faqs.map((f) => ({
    '@type': 'Question',
    name: f.q,
    acceptedAnswer: { '@type': 'Answer', text: f.a },
  })),
});
