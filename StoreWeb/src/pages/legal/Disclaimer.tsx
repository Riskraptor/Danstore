import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const Disclaimer = () => (
  <PageLayout breadcrumbs={[{ name: 'Disclaimer', path: '/disclaimer' }]}>
    <SEO
      title="Disclaimer"
      description="DanStore is an independent tool and is not affiliated with Microsoft. Metadata is provided as-is from third-party services."
      path="/disclaimer"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Disclaimer', path: '/disclaimer' }])}
    />
    <Prose>
      <h1>Disclaimer</h1>

      <h2>Independence</h2>
      <p>{SITE.independence}</p>

      <h2>Information accuracy</h2>
      <p>
        The application and package information shown on {SITE.name} is retrieved in real time from
        Microsoft's public catalogue services. It may be incomplete, delayed, cached, or
        occasionally inaccurate. Always verify critical details (such as publisher, version, and
        architecture) against the official source before relying on them.
      </p>

      <h2>No hosting or redistribution</h2>
      <p>
        {SITE.name} does not host, modify, repackage, or redistribute application files. Download
        links resolve to Microsoft's own content delivery network, and any software is subject to its
        publisher's licence and Microsoft's terms.
      </p>

      <h2>External links</h2>
      <p>
        {SITE.name} may link to third-party websites and official sources. We are not responsible for
        the content, policies, or availability of external sites.
      </p>

      <h2>Use at your own risk</h2>
      <p>
        The service is provided “as is”, without warranties of any kind. Your use of {SITE.name} and
        of any software you obtain through official sources is at your own risk.
      </p>
    </Prose>
  </PageLayout>
);

export default Disclaimer;
