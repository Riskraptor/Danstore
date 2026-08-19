import { ReactNode } from 'react';

/**
 * Readable long-form content wrapper styled with the app's design tokens
 * (works in both light and dark themes without the typography plugin's
 * hard-coded colours). Applies consistent spacing and heading hierarchy to
 * plain semantic HTML children.
 */
export const Prose = ({ children, className = '' }: { children: ReactNode; className?: string }) => (
  <div
    className={
      'max-w-none text-sm leading-relaxed text-muted-foreground ' +
      '[&_h1]:text-2xl [&_h1]:sm:text-3xl [&_h1]:font-bold [&_h1]:text-foreground [&_h1]:mb-3 [&_h1]:tracking-tight ' +
      '[&_h2]:text-lg [&_h2]:font-semibold [&_h2]:text-foreground [&_h2]:mt-8 [&_h2]:mb-2 ' +
      '[&_h3]:text-base [&_h3]:font-semibold [&_h3]:text-foreground [&_h3]:mt-6 [&_h3]:mb-2 ' +
      '[&_p]:my-3 [&_ul]:my-3 [&_ul]:list-disc [&_ul]:pl-5 [&_ol]:my-3 [&_ol]:list-decimal [&_ol]:pl-5 ' +
      '[&_li]:my-1 [&_a]:text-primary [&_a]:underline [&_a]:underline-offset-2 hover:[&_a]:opacity-80 ' +
      '[&_code]:rounded [&_code]:bg-muted [&_code]:px-1 [&_code]:py-0.5 [&_code]:text-xs [&_code]:font-mono ' +
      '[&_strong]:text-foreground [&_strong]:font-semibold ' + className
    }
  >
    {children}
  </div>
);

export default Prose;
