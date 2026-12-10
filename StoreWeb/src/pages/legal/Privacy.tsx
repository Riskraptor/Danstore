import { Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { PAGE_UPDATED, formatMonth } from '@/content/pageDates';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const UPDATED = formatMonth(PAGE_UPDATED['/privacy']);

const Privacy = () => (
  <PageLayout breadcrumbs={[{ name: 'Privacy Policy', path: '/privacy' }]}>
    <SEO
      title="Privacy Policy"
      description="How DanStore handles data: no accounts, no cookies, no sale of personal data. What it processes, what your browser stores, what Microsoft sees, and your rights under Kenya’s Data Protection Act."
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
          Microsoft’s public catalogue services to return results. Queries are used only to serve
          your request and for aggregate rate-limiting/abuse-prevention.
        </li>
        <li>
          <strong>Basic technical data</strong>, such as your IP address and request headers, is
          processed transiently by our hosting providers (Vercel and Render) and used for delivering
          the site, security, and per-client rate limiting. We do not build advertising profiles from
          it.
        </li>
        <li>
          <strong>Donations:</strong> payments are made on Ko-fi, which handles the payment details. Ko-fi then
          tells {SITE.name} the supporter’s display name, message, amount and email address. {SITE.name} keeps the
          name, message and amount, shows the name and message publicly only if the supporter chose that on Ko-fi, and
          keeps the email address only as a one-way hash (it can’t be turned back into the address).
        </li>
      </ul>

      <h2>Stored on your device</h2>
      <p>
        {SITE.name} sets no cookies. It keeps a few settings in your browser’s storage, which never leave your device:
      </p>
      <ul>
        <li>your theme (light, dark or system) and Store region and language;</li>
        <li>your recent searches, which you can clear from the home page;</li>
        <li>when a rate limit ends, so the wait survives a reload;</li>
        <li>whether you dismissed the “install the app” prompt;</li>
        <li>the tools’ form inputs, for the current tab only (cleared when the tab closes);</li>
        <li>the site’s own files, cached by its service worker so it loads faster and works offline.</li>
      </ul>
      <p>Clearing your browser’s site data for {SITE.name} removes all of it.</p>

      <h2>Reports and suggestions</h2>
      <p>
        If you use the <Link to="/feedback">feedback form</Link>, {SITE.name} receives what you type: your message and,
        for a report about an app, which app it is and what is wrong. If you add an email address, that is sent too, so
        we can reply. Nothing else is attached: the website sends no log or device details. The report goes to our
        backend, which files it as a private issue on GitHub that only the {SITE.name} team can read. It is kept
        until it has been dealt with, and you can ask for it to be deleted through the{' '}
        <Link to="/contact">contact page</Link>. If sending fails, the form offers to open WhatsApp with the same text
        instead.
      </p>

      <h2>Content loaded from Microsoft</h2>
      <p>
        App icons, screenshots and other Store artwork load straight from Microsoft’s and Xbox’s image servers, and
        package files download straight from Microsoft’s servers. Your browser contacts those servers directly, so
        Microsoft receives your IP address and browser details as it would on any Microsoft website, under Microsoft’s
        privacy statement.
      </p>

      <h2>Cookies and analytics</h2>
      <p>
        {SITE.name} sets no cookies and runs no analytics or tracking scripts. If aggregate analytics
        are ever added, this policy will describe them, and any choices available to you, first.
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
        <li><strong>Microsoft:</strong> Store and package information comes from Microsoft’s public services; images and files load from Microsoft’s servers (see above).</li>
        <li><strong>Vercel:</strong> hosts the website.</li>
        <li><strong>Render:</strong> hosts the backend that talks to Microsoft’s services.</li>
        <li><strong>Ko-fi:</strong> processes donations.</li>
        <li><strong>WhatsApp (Meta):</strong> carries messages you send through the contact links.</li>
      </ul>
      <p>Each provider processes data under its own privacy policy.</p>

      <h2>Data retention</h2>
      <p>
        {SITE.name} does not keep your searches or lookups in a database. Short-lived logs kept for
        security and reliability are kept only as long as those purposes need. Donation records are
        kept so supporters can be thanked and the donation total shown.
      </p>

      <h2>Your rights</h2>
      <p>
        {SITE.name} is run from Kenya. Under Kenya’s Data Protection Act, 2019, you have the right to be told how
        personal data about you is used, to access it, to have it corrected or deleted, and to object to its
        processing. Because {SITE.name} has no accounts, the only personal data it may hold is a donation record or a
        message you sent. To ask about it, use the <Link to="/contact">contact page</Link>. You can also complain to
        Kenya’s Office of the Data Protection Commissioner.
      </p>
    </Prose>
  </PageLayout>
);

export default Privacy;
