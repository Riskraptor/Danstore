interface LoaderProps {
  /** Announced to assistive tech and shown beneath the dots when provided. */
  label?: string;
  className?: string;
}

/**
 * The app's single loading indicator: three dots easing in sequence. Quieter
 * than a spinning ring, and it reads as "working" rather than "stuck".
 */
export const Loader = ({ label, className = '' }: LoaderProps) => (
  <div className={`flex flex-col items-center justify-center gap-3 ${className}`} role="status">
    <div className="flex items-end gap-1.5" aria-hidden="true">
      {[0, 1, 2].map((i) => (
        <span
          key={i}
          className="loader-dot h-2 w-2 rounded-full bg-primary"
          style={{ animationDelay: `${i * 0.16}s` }}
        />
      ))}
    </div>
    {label ? (
      <p className="text-sm text-muted-foreground">{label}</p>
    ) : (
      <span className="sr-only">Loading</span>
    )}
  </div>
);

export default Loader;
