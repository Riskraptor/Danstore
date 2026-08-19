import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const AffiliateDisclosure = () => (
  <PageLayout breadcrumbs={[{ name: 'Affiliate Disclosure', path: '/affiliate-disclosure' }]}>
    <SEO
      title="Affiliate Disclosure"
      description="DanStore's position on advertising and affiliate links, and how sponsored content is labelled and kept separate from official download links."
      path="/affiliate-disclosure"
      jsonLd={breadcrumbLd([
        { name: 'Home', path: '/' },
        { name: 'Affiliate Disclosure', path: '/affiliate-disclosure' },
      ])}
    />
    <Prose>
      <h1>Advertising &amp; Affiliate Disclosure</h1>

      <h2>Current status</h2>
      <p>
        At present, {SITE.name} does not display advertising and contains no affiliate links. This
        page describes how such placements will be handled if they are introduced, so expectations
        are clear in advance.
      </p>

      <h2>How we will label monetised content</h2>
      <ul>
        <li><strong>Advertisement</strong> — third-party ads (for example, Google AdSense) will be labelled “Advertisement”.</li>
        <li><strong>Affiliate offer</strong> — links that may earn a commission will be clearly disclosed as affiliate/sponsored.</li>
        <li><strong>Official download</strong> — links to official sources will never be styled or positioned to look like an ad or an affiliate offer.</li>
      </ul>

      <h2>Our commitments</h2>
      <ul>
        <li>Ads and affiliate links will never imitate download buttons or navigation.</li>
        <li>Monetised placements will not cover content or cause accidental clicks.</li>
        <li>An affiliate relationship, where one exists, will be disclosed on the relevant page.</li>
        <li>We will only add an affiliate link when the destination program is genuinely configured.</li>
      </ul>

      <h2>Independence</h2>
      <p>{SITE.independence}</p>
    </Prose>
  </PageLayout>
);

export default AffiliateDisclosure;
