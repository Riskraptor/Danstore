import { useLocation } from 'react-router-dom';
import { Heart, Server, ShieldCheck, Zap } from 'lucide-react';
import PageLayout from '@/components/PageLayout';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { DonationFlow, type DonationEntryPoint } from '@/components/DonationFlow';
import { SITE } from '@/lib/site';

const ENTRY_POINTS: DonationEntryPoint[] = ['header', 'footer', 'route', 'limit', 'unknown'];

// What donations actually pay for. Deliberately qualitative: DanStore does not
// publish donation totals or goal figures, so no amounts or progress are shown.
const SUPPORTS = [
  {
    icon: Server,
    title: 'Hosting and bandwidth',
    body: 'Keeps the API and the site online, including the servers that fetch package information on demand.',
  },
  {
    icon: Zap,
    title: 'Faster lookups',
    body: 'Better hardware means shorter cold starts and quicker package and product queries.',
  },
  {
    icon: ShieldCheck,
    title: 'Maintenance',
    body: 'Time spent keeping DanStore working as Microsoft’s services change, and fixing issues people report.',
  },
];

const Donate = () => {
  const location = useLocation();
  // The entry point is only a label for context; anything unrecognised falls
  // back to a neutral value rather than being rendered as-is.
  const requested = new URLSearchParams(location.search).get('from') as DonationEntryPoint | null;
  const entryPoint: DonationEntryPoint =
    requested && ENTRY_POINTS.includes(requested) ? requested : 'route';

  return (
    <PageLayout narrow={false} breadcrumbs={[{ name: 'Support DanStore', path: '/donate' }]}>
      <SEO
        title="Support DanStore"
        description="DanStore is a free, independent Windows app discovery and package-information tool. Donations are voluntary and help cover hosting, bandwidth and maintenance."
        path="/donate"
        jsonLd={[breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Support DanStore', path: '/donate' }])]}
      />

      <div className="max-w-3xl">
        <span className="inline-flex items-center gap-1.5 rounded-full border border-destructive/30 bg-destructive/10 px-3 py-1 text-xs font-medium text-destructive">
          <Heart className="h-3.5 w-3.5" aria-hidden="true" />
          Support this project
        </span>
        <h1 className="mt-3 text-2xl sm:text-3xl font-bold tracking-tight text-foreground">
          Help keep {SITE.name} running
        </h1>
        <p className="mt-2 text-sm sm:text-base text-muted-foreground">
          {SITE.name} is free to use and has no ads gating its tools. Donations are entirely
          voluntary — nothing on the site is locked behind them — and they go towards the running
          costs of keeping it available.
        </p>
      </div>

      <div className="mt-8 grid items-start gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,420px)]">
        {/* What support pays for */}
        <div className="order-2 lg:order-1">
          <h2 className="text-sm font-semibold uppercase tracking-wide text-foreground">
            What your support pays for
          </h2>
          <ul className="mt-3 space-y-3 list-none pl-0">
            {SUPPORTS.map(({ icon: Icon, title, body }) => (
              <li key={title} className="flex gap-3 rounded-xl border border-border bg-card/40 p-4">
                <Icon className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
                <div>
                  <p className="text-sm font-medium text-foreground">{title}</p>
                  <p className="mt-0.5 text-xs leading-relaxed text-muted-foreground">{body}</p>
                </div>
              </li>
            ))}
          </ul>

          <div className="mt-6 rounded-xl border border-border bg-muted/30 p-4">
            <h2 className="text-sm font-semibold text-foreground">Before you send anything</h2>
            <ul className="mt-2 space-y-1.5 text-xs leading-relaxed text-muted-foreground">
              <li>
                Donations are voluntary gifts. They are not a purchase, they buy no licence, and
                they grant no access to any software.
              </li>
              <li>
                Cryptocurrency transfers cannot be reversed. Check the address and network before
                sending, and send a small test amount first if you are unsure.
              </li>
              <li>
                {SITE.name} never asks for your private keys, seed phrase or wallet credentials.
                Only ever send from a wallet you control.
              </li>
              <li>
                Only the addresses shown on this page are ours. Ignore any address sent to you by
                someone claiming to represent {SITE.name}.
              </li>
            </ul>
          </div>
        </div>

        {/* The flow itself */}
        <div className="order-1 lg:order-2 lg:sticky lg:top-20">
          <DonationFlow entryPoint={entryPoint} />
        </div>
      </div>
    </PageLayout>
  );
};

export default Donate;
