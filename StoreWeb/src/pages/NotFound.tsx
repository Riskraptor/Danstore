import { Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import { SEO } from '@/components/SEO';
import { Button } from '@/components/ui/button';

const NotFound = () => (
  <PageLayout>
    <SEO title="Page not found" noindex />
    <div className="mx-auto max-w-md py-16 text-center">
      <p className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">404</p>
      <h1 className="mt-2 text-2xl font-bold tracking-tight text-foreground sm:text-3xl">
        That page doesn’t exist
      </h1>
      <p className="mt-3 text-sm text-muted-foreground">
        The link may be out of date, or the address was typed incorrectly.
      </p>
      <div className="mt-6 flex flex-wrap justify-center gap-2">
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
