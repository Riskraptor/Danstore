import PageLayout from '@/components/PageLayout';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { DonationPanel } from '@/components/DonationPanel';
import { SITE } from '@/lib/site';

/**
 * Shareable, crawlable home for the support panel. Inside the app the same
 * panel opens as a popup; this page exists for direct links and search.
 */
const Donate = () => (
  <PageLayout narrow breadcrumbs={[{ name: 'Support DanStore', path: '/donate' }]}>
    <SEO
      title="Support DanStore"
      description="DanStore is a free, independent Windows app discovery and package-information tool. If it saves you time, you can buy the developer a coffee."
      path="/donate"
      jsonLd={[breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Support DanStore', path: '/donate' }])]}
    />

    <div className="mx-auto max-w-md">
      <h1 className="mb-4 text-center text-2xl font-bold tracking-tight text-foreground sm:text-3xl">
        Help keep {SITE.name} running
      </h1>
      <div className="overflow-hidden rounded-2xl border border-border bg-card shadow-lg">
        <DonationPanel />
      </div>
      <p className="mt-4 text-center text-xs text-muted-foreground">
        {SITE.name} is free to use. Support is voluntary and goes towards hosting and upkeep.
      </p>
    </div>
  </PageLayout>
);

export default Donate;
