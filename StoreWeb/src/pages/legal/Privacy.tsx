import { Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const UPDATED = 'August 2026';

const Privacy = () => (
  <PageLayout breadcrumbs={[{ name: 'Privacy Policy', path: '/privacy' }]}>
    <SEO
      title="Privacy Policy"
      description="How DanStore handles data. DanStore has no user accounts and does not sell personal data. Read about the limited data processed to operate the service."
      path="/privacy"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Privacy Policy', path: '/privacy' }])}
    />
    <Prose>
      <h1>Privacy Policy</h1>
      <p><strong>Last updated:</strong> {UPDATED}</p>
      <p>
        This policy explains what information {SITE.name} processes when you use the website at{' '}
        <a href={SITE.url}>{SITE.url}</a>. {SITE.name} is designed to collect as little personal data
        as possible.
      </p>

      <h2>No accounts, no profiles</h2>
      <p>
        {SITE.name} has no login, no user accounts, and no user database. We do not ask for your
        name, email address, or payment details to use the tools.
      </p>

      <h2>Information processed</h2>
      <ul>
        <li>
          <strong>Search and lookup queries</strong> you submit are sent to our backend and to
          Microsoft's public catalogue services to return results. Queries are used only to serve
          your request and for aggregate rate-limiting/abuse-prevention.
        </li>
        <li>
          <strong>Basic technical data</strong>, such as your IP address and request headers, is
          processed transiently by our hosting providers (Vercel and Render) and used for delivering
          the site, security, and per-client rate limiting. We do not build advertising profiles from
          it.
        </li>
        <li>
          <strong>Local device storage:</strong> the app stores your recent tab/session state in
          your browser (local storage) so the interface remembers your last inputs. This never leaves
          your device.
        </li>
      </ul>

      <h2>Cookies and analytics</h2>
      <p>
        {SITE.name} does not set advertising cookies. If privacy-conscious, aggregate analytics are
        enabled in future, this policy will be updated to describe them and any choices available to
        you.
      </p>

      <h2>Advertising (future)</h2>
      <p>
        {SITE.name} may display advertising in the future (for example, Google AdSense). If and when
        that happens, third-party vendors may use cookies to serve ads based on your prior visits.
        This section will be updated with specifics and opt-out links before any ads are shown, and
        an advertising/consent notice will be provided where required by law.
      </p>

      <h2>Third-party services</h2>
      <ul>
        <li><strong>Microsoft:</strong> catalogue and package metadata are retrieved from Microsoft's public services.</li>
        <li><strong>Vercel:</strong> hosts the website and edge functions.</li>
        <li><strong>Render:</strong> hosts the backend API.</li>
      </ul>
      <p>Each provider processes data under its own privacy policy.</p>

      <h2>Data retention</h2>
      <p>
        {SITE.name} does not persist your queries in a long-term database. Transient logs kept for
        security and reliability are retained only as long as needed for those purposes.
      </p>

      <h2>Your choices</h2>
      <p>
        Because {SITE.name} holds no account data about you, there is generally nothing to export or
        delete on our side. For questions about privacy, use the <Link to="/contact">contact page</Link>.
      </p>
    </Prose>
  </PageLayout>
);

export default Privacy;
