import { Link } from 'react-router-dom';

/**
 * What to try when a lookup finds nothing: the shape of a Product ID, and
 * the ways to find the right one. Replaces Microsoft's terse
 * "Product not found in Production".
 */
export const NotFoundHelp = ({ id, typeLabel }: { id: string; typeLabel?: string }) => (
  <span className="mt-2 block space-y-2 text-sm text-muted-foreground">
    <span className="block">
      Nothing in the Microsoft Store matches <span className="font-mono text-foreground">{id}</span>
      {typeLabel ? ` as a ${typeLabel}` : ''}.
    </span>
    <span className="block">
      A Product ID has 12 letters and digits and usually starts with 9 or XP, like{' '}
      <span className="font-mono text-foreground">9NKSQGP7F2NH</span>. You can also paste the app’s Store link.
    </span>
    <span className="flex flex-wrap justify-center gap-x-4 gap-y-1">
      <Link to="/" className="font-medium text-primary-text hover:underline">
        Search by name
      </Link>
      <Link to="/guides/find-microsoft-store-product-id" className="font-medium text-primary-text hover:underline">
        How to find a Product ID
      </Link>
    </span>
  </span>
);

export default NotFoundHelp;
