import { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { ChevronRight } from 'lucide-react';
import Header from '@/components/Header';
import Footer from '@/components/Footer';

export interface Crumb {
  name: string;
  path: string;
}

interface PageLayoutProps {
  children: ReactNode;
  /** Breadcrumb trail (excluding Home, which is prepended automatically). */
  breadcrumbs?: Crumb[];
  /** Constrain content width for readable long-form pages. */
  narrow?: boolean;
}

/**
 * Shared shell for static content pages (legal, guides, about…). Reuses the
 * existing Header and Footer so navigation and branding stay consistent, and
 * renders accessible breadcrumbs with real crawlable links.
 */
export const PageLayout = ({ children, breadcrumbs = [], narrow = true }: PageLayoutProps) => {
  const trail: Crumb[] = [{ name: 'Home', path: '/' }, ...breadcrumbs];
  return (
    <div className="flex min-h-screen flex-col bg-background">
      <Header />
      <main className={`container flex-1 py-8 sm:py-12 ${narrow ? 'max-w-3xl' : ''}`}>
        {breadcrumbs.length > 0 && (
          <nav aria-label="Breadcrumb" className="mb-6">
            <ol className="flex flex-wrap items-center gap-1.5 text-[0.8125rem] text-muted-foreground">
              {trail.map((c, i) => {
                const last = i === trail.length - 1;
                return (
                  <li key={c.path} className="flex items-center gap-1.5">
                    {last ? (
                      <span className="text-foreground" aria-current="page">{c.name}</span>
                    ) : (
                      <Link to={c.path} className="transition-colors hover:text-foreground">{c.name}</Link>
                    )}
                    {!last && <ChevronRight className="h-3.5 w-3.5 opacity-60" aria-hidden="true" />}
                  </li>
                );
              })}
            </ol>
          </nav>
        )}
        {children}
      </main>
      <Footer />
    </div>
  );
};

export default PageLayout;
