import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';
import { MessageCircle } from 'lucide-react';

const CATEGORIES: { label: string; note: string; prefill: string }[] = [
  { label: 'General inquiry', note: 'Questions about DanStore or how it works.', prefill: 'DanStore | General inquiry: ' },
  { label: 'Bug report', note: 'Something is broken or behaving unexpectedly.', prefill: 'DanStore | Bug report: ' },
  { label: 'Security report', note: 'Report a vulnerability or security concern.', prefill: 'DanStore | Security report: ' },
  { label: 'Copyright / DMCA', note: 'Report infringing content or request review.', prefill: 'DanStore | Copyright/DMCA: ' },
  { label: 'App removal request', note: 'Publishers requesting a listing be hidden.', prefill: 'DanStore | App removal request: ' },
  { label: 'Partnership', note: 'Collaboration or partnership proposals.', prefill: 'DanStore | Partnership: ' },
  { label: 'Advertising', note: 'Advertising or sponsorship enquiries.', prefill: 'DanStore | Advertising: ' },
];

const waLink = (prefill: string) => `${SITE.whatsappUrl}?text=${encodeURIComponent(prefill)}`;

const Contact = () => (
  <PageLayout breadcrumbs={[{ name: 'Contact', path: '/contact' }]}>
    <SEO
      title="Contact DanStore"
      description="Get in touch with DanStore for general questions, bug reports, security disclosures, copyright/DMCA matters, app removal requests, partnerships or advertising."
      path="/contact"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Contact', path: '/contact' }])}
    />
    <Prose>
      <h1>Contact</h1>
      <p>
        The fastest way to reach {SITE.name} is via WhatsApp. Pick the category that best matches your
        message so it can be routed and answered quickly.
      </p>
    </Prose>

    <div className="mt-6 grid grid-cols-1 sm:grid-cols-2 gap-3">
      {CATEGORIES.map((c) => (
        <a
          key={c.label}
          href={waLink(c.prefill)}
          target="_blank"
          rel="noopener noreferrer"
          className="group rounded-xl border border-border bg-card/40 p-4 hover:border-primary/50 hover:bg-primary/5 transition-colors focus:outline-none focus:ring-2 focus:ring-ring"
        >
          <div className="flex items-center gap-2 mb-1">
            <MessageCircle className="h-4 w-4 text-primary" aria-hidden="true" />
            <span className="text-sm font-semibold text-foreground">{c.label}</span>
          </div>
          <p className="text-xs text-muted-foreground">{c.note}</p>
        </a>
      ))}
    </div>

    <Prose className="mt-8">
      <h2>Security disclosures</h2>
      <p>
        If you are reporting a security vulnerability, please avoid including exploit details in a
        first message; share enough to start a private conversation and we will follow up. We
        appreciate responsible disclosure.
      </p>
      <h2>Response times</h2>
      <p>
        {SITE.name} is maintained by an independent developer, so responses are best-effort. Valid
        copyright, security, and removal requests are prioritised.
      </p>
    </Prose>
  </PageLayout>
);

export default Contact;
