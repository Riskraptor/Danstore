import { Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const Copyright = () => (
  <PageLayout breadcrumbs={[{ name: 'Copyright & DMCA', path: '/copyright' }]}>
    <SEO
      title="Copyright & DMCA Policy"
      description="How to report copyright concerns or request removal of content from DanStore. DanStore does not host application files."
      path="/copyright"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Copyright & DMCA', path: '/copyright' }])}
    />
    <Prose>
      <h1>Copyright &amp; DMCA Policy</h1>

      <h2>What DanStore hosts</h2>
      <p>
        {SITE.name} does not host, store, or distribute application binaries. The service displays
        publicly available metadata retrieved from Microsoft's catalogue services, and any download
        links resolve to Microsoft's own content delivery network. Requests to take down an actual
        application file must be directed to the hosting party (Microsoft) or the software's
        publisher.
      </p>

      <h2>Reporting content on DanStore</h2>
      <p>
        If you believe that content displayed on {SITE.name} (for example, a description or metadata
        entry) infringes your rights, or you would like a specific listing suppressed, you may submit
        a request. Please include:
      </p>
      <ul>
        <li>Your name and your relationship to the rights holder.</li>
        <li>Identification of the specific page or listing (a URL).</li>
        <li>A description of the concern and the outcome you are requesting.</li>
        <li>
          A statement that the information in your notice is accurate and that you are authorised to
          act on behalf of the rights holder.
        </li>
      </ul>
      <p>
        Send the request through the <Link to="/contact">contact page</Link>. Valid, actionable requests
        are reviewed and handled promptly.
      </p>

      <h2>App removal requests</h2>
      <p>
        Publishers who want a specific app listing hidden from {SITE.name} may request removal via the
        same channel. Because listings reflect live Microsoft catalogue data, removal is applied at
        the {SITE.name} presentation layer.
      </p>

      <h2>Counter-notice</h2>
      <p>
        If content you posted or that concerns you was affected by a request and you believe this was
        in error, you may reply through the contact channel to have the matter reviewed.
      </p>
    </Prose>
  </PageLayout>
);

export default Copyright;
