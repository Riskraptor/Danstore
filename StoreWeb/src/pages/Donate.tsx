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
      description="DanStore is free and run by one developer. If it saves you time, you can support it on Ko-fi."
      path="/donate"
      jsonLd={[breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Support DanStore', path: '/donate' }])]}
    />

    <div className="mx-auto max-w-md">
      <h1 className="text-center text-[28px] font-semibold tracking-[-0.02em] text-foreground sm:text-[32px]">
        Help keep {SITE.name} running
      </h1>
      <p className="mx-auto mt-3 max-w-sm text-center text-[15px] leading-relaxed text-muted-foreground">
        {SITE.name} is free to use and run by one person. If it saved you time, a contribution helps pay for hosting.
      </p>
      <div className="mt-8 overflow-hidden rounded-lg border border-border bg-card shadow-sm">
        <DonationPanel showIntro={false} />
      </div>
    </div>
  </PageLayout>
);

export default Donate;
