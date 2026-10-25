import { Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { PAGE_UPDATED, formatMonth } from '@/content/pageDates';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const UPDATED = formatMonth(PAGE_UPDATED['/terms']);

const Terms = () => (
  <PageLayout breadcrumbs={[{ name: 'Terms of Use', path: '/terms' }]}>
    <SEO
      title="Terms of Use"
      description="The terms for using DanStore, an independent tool for Microsoft Store app details and package files."
      path="/terms"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Terms of Use', path: '/terms' }])}
    />
    <Prose>
      <h1>Terms of Use</h1>
      <p><strong>Last updated:</strong> {UPDATED}</p>
      <p>
        By accessing {SITE.name} at <a href={SITE.url}>{SITE.url}</a>, you agree to these terms. If
        you do not agree, please do not use the service.
      </p>

      <h2>The service</h2>
      <p>
        {SITE.name} provides tools to search for Windows applications and view publicly available
        package metadata retrieved from Microsoft's catalogue services. It is provided free of
        charge, on an “as is” and “as available” basis, for informational and personal use.
      </p>

      <h2>Acceptable use</h2>
      <ul>
        <li>Do not use the service to break the law or infringe others' rights.</li>
        <li>Do not attempt to disrupt, overload, scrape at abusive volume, or circumvent request limits.</li>
        <li>Do not use the service to redistribute software in violation of its licence.</li>
        <li>Automated access must respect the request limits and the crawl rules published for the site.</li>
      </ul>

      <h2>Software, downloads and licences</h2>
      <p>
        {SITE.name} does not host or distribute application files. Package and download links resolve
        to Microsoft's own content delivery network. Any software you obtain is governed by its
        publisher's licence terms and by Microsoft's terms. You are responsible for complying with
        those terms.
      </p>

      <h2>No warranty</h2>
      <p>
        Metadata is provided by third-party services and may be incomplete, delayed, or inaccurate.
        {' '}{SITE.name} makes no warranty as to accuracy, availability, or fitness for a particular
        purpose.
      </p>

      <h2>Limitation of liability</h2>
      <p>
        To the maximum extent permitted by law, {SITE.name} and its author are not liable for any
        damages arising from your use of, or inability to use, the service.
      </p>

      <h2>Independence and trademarks</h2>
      <p>{SITE.independence}</p>

      <h2>Changes</h2>
      <p>
        These terms may be updated from time to time; the “last updated” date reflects the latest
        version. Continued use after changes constitutes acceptance.
      </p>

      <h2>Contact</h2>
      <p>Questions about these terms can be sent via the <Link to="/contact">contact page</Link>.</p>
    </Prose>
  </PageLayout>
);

export default Terms;
