import { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { ChevronRight, Home } from 'lucide-react';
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
    <div className="min-h-screen flex flex-col bg-background mobile-scroll">
      <div className="app-backdrop" aria-hidden="true" />
      <Header />
      <main className={`flex-1 container py-6 sm:py-10 relative ${narrow ? 'max-w-3xl' : ''}`}>
        {breadcrumbs.length > 0 && (
          <nav aria-label="Breadcrumb" className="mb-6">
            <ol className="flex flex-wrap items-center gap-1 text-xs text-muted-foreground">
              {trail.map((c, i) => {
                const last = i === trail.length - 1;
                return (
                  <li key={c.path} className="flex items-center gap-1">
                    {i === 0 && <Home className="h-3 w-3" aria-hidden="true" />}
                    {last ? (
                      <span className="text-foreground font-medium" aria-current="page">{c.name}</span>
                    ) : (
                      <Link to={c.path} className="hover:text-primary hover:underline">{c.name}</Link>
                    )}
                    {!last && <ChevronRight className="h-3 w-3" aria-hidden="true" />}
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
