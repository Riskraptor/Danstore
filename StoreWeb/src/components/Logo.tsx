import { cn } from '@/lib/utils';

/**
 * The DanStore mark: a package (the thing the site hands you) on the brand
 * tile. Kept as inline SVG so it is sharp at every size and never waits on a
 * download. public/favicon.svg is the same drawing; keep them in step.
 */
export const LogoMark = ({ size = 28, className }: { size?: number; className?: string }) => (
  <svg
    width={size}
    height={size}
    viewBox="0 0 32 32"
    className={cn('shrink-0', className)}
    aria-hidden="true"
    focusable="false"
  >
    <rect width="32" height="32" rx="7.5" fill="#0E5DD3" />
    <path d="M16 6.75 24.25 11.5 16 16.25 7.75 11.5Z" fill="#fff" />
    <path d="M7.75 12.75 15.4 17.15V25.9L7.75 21.5Z" fill="#fff" fillOpacity="0.72" />
    <path d="M24.25 12.75 16.6 17.15V25.9L24.25 21.5Z" fill="#fff" fillOpacity="0.46" />
  </svg>
);

/** Mark and wordmark, as used in the header. */
export const Logo = ({ className }: { className?: string }) => (
  <span className={cn('inline-flex items-center gap-2', className)}>
    <LogoMark size={26} />
    <span className="text-[0.9375rem] font-semibold tracking-[-0.02em] text-foreground">DanStore</span>
  </span>
);

export default Logo;
