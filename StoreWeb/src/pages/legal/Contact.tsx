import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { Link } from 'react-router-dom';
import { SITE } from '@/lib/site';
import { ArrowUpRight } from 'lucide-react';

const CATEGORIES: { label: string; note: string; prefill: string }[] = [
  { label: 'A question', note: 'About DanStore, or about using it.', prefill: 'DanStore | General inquiry: ' },
  { label: 'Something is broken', note: 'A page, a lookup or a download that does not work.', prefill: 'DanStore | Bug report: ' },
  { label: 'A security issue', note: 'A vulnerability or security concern.', prefill: 'DanStore | Security report: ' },
  { label: 'Copyright or DMCA', note: 'Content you believe infringes your rights.', prefill: 'DanStore | Copyright/DMCA: ' },
  { label: 'Removing an app', note: 'For publishers who want a listing hidden.', prefill: 'DanStore | App removal request: ' },
  { label: 'Advertising or partnerships', note: 'Sponsorship or working together.', prefill: 'DanStore | Partnership: ' },
];

const waLink = (prefill: string) => `${SITE.whatsappUrl}?text=${encodeURIComponent(prefill)}`;

const Contact = () => (
  <PageLayout breadcrumbs={[{ name: 'Contact', path: '/contact' }]}>
    <SEO
      title="Contact DanStore"
      description="Contact DanStore on WhatsApp about questions, bugs, security issues, copyright and DMCA matters, or app removal requests."
      path="/contact"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Contact', path: '/contact' }])}
    />
    <Prose>
      <h1>Contact</h1>
      <p>
        The quickest way to reach {SITE.name} is WhatsApp. Pick what your message is about and it opens a chat with the
        topic already filled in. To report a problem with an app, suggest an app or share an idea, use the{' '}
        <Link to="/feedback">feedback form</Link>.
      </p>
    </Prose>

    <ul className="mt-6 max-w-[68ch] divide-y divide-border overflow-hidden rounded-lg border border-border">
      {CATEGORIES.map((c) => (
        <li key={c.label}>
          <a
            href={waLink(c.prefill)}
            target="_blank"
            rel="noopener noreferrer"
            className="group flex items-center gap-4 bg-card px-4 py-3.5 transition-colors hover:bg-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring"
          >
            <span className="min-w-0 flex-1">
              <span className="block text-[0.9375rem] font-medium text-foreground">{c.label}</span>
              <span className="mt-0.5 block text-[0.8125rem] text-muted-foreground">{c.note}</span>
            </span>
            <span className="flex shrink-0 items-center gap-1 text-[0.8125rem] text-muted-foreground group-hover:text-foreground">
              WhatsApp
              <ArrowUpRight className="h-3.5 w-3.5" aria-hidden="true" />
            </span>
          </a>
        </li>
      ))}
    </ul>

    <Prose className="mt-8">
      <h2>Security reports</h2>
      <p>
        Please leave exploit details out of the first message. Say enough to start a private conversation, and the
        details can follow there.
      </p>
      <h2>Replies</h2>
      <p>
        {SITE.name} is run by one developer, so replies can take a while. Copyright, security and removal requests are
        answered first.
      </p>
    </Prose>
  </PageLayout>
);

export default Contact;
