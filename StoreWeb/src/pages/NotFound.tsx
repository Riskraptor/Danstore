import { Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import { SEO } from '@/components/SEO';
import { Button } from '@/components/ui/button';

const NotFound = () => (
  <PageLayout>
    <SEO title="Page not found" noindex />
    <div className="mx-auto max-w-md py-16 text-center">
      <p className="font-mono text-sm text-muted-foreground">404</p>
      <h1 className="mt-2 text-[1.75rem] font-semibold tracking-[-0.02em] text-foreground">
        That page doesn’t exist
      </h1>
      <p className="mt-3 text-[0.9375rem] text-muted-foreground">
        The link may be out of date, or the address was typed incorrectly.
      </p>
      <div className="mt-8 flex flex-wrap justify-center gap-2">
        <Button asChild>
          <Link to="/">Search apps</Link>
        </Button>
        <Button asChild variant="outline">
          <Link to="/guides">Read the guides</Link>
        </Button>
      </div>
    </div>
  </PageLayout>
);

export default NotFound;
