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
      'max-w-[68ch] text-[0.9375rem] leading-7 text-foreground/85 ' +
      '[&_h1]:mb-4 [&_h1]:text-[1.75rem] [&_h1]:font-semibold [&_h1]:leading-tight [&_h1]:tracking-[-0.02em] [&_h1]:text-foreground sm:[&_h1]:text-[2.125rem] ' +
      '[&_h2]:mb-2 [&_h2]:mt-10 [&_h2]:text-xl [&_h2]:font-semibold [&_h2]:tracking-[-0.015em] [&_h2]:text-foreground ' +
      '[&_h3]:mb-2 [&_h3]:mt-7 [&_h3]:text-base [&_h3]:font-semibold [&_h3]:text-foreground ' +
      '[&_p]:my-4 [&_ul]:my-4 [&_ul]:list-disc [&_ul]:pl-5 [&_ol]:my-4 [&_ol]:list-decimal [&_ol]:pl-5 ' +
      '[&_li]:my-1.5 [&_li]:pl-1 [&_li::marker]:text-muted-foreground ' +
      '[&_a]:font-medium [&_a]:text-primary [&_a]:underline [&_a]:decoration-primary/30 [&_a]:underline-offset-[3px] hover:[&_a]:decoration-primary ' +
      '[&_code]:rounded [&_code]:border [&_code]:border-border [&_code]:bg-muted [&_code]:px-1.5 [&_code]:py-px [&_code]:font-mono [&_code]:text-[0.8125rem] ' +
      // Command blocks: one scrolling box, the code inside it unboxed.
      '[&_pre]:my-4 [&_pre]:overflow-x-auto [&_pre]:rounded-lg [&_pre]:border [&_pre]:border-border [&_pre]:bg-muted [&_pre]:px-4 [&_pre]:py-3 [&_pre]:leading-6 ' +
      '[&_pre_code]:whitespace-pre-wrap [&_pre_code]:break-words [&_pre_code]:border-0 [&_pre_code]:bg-transparent [&_pre_code]:p-0 ' +
      '[&_strong]:font-semibold [&_strong]:text-foreground ' +
      '[&_table]:my-6 [&_table]:w-full [&_table]:text-sm [&_th]:border-b [&_th]:border-border [&_th]:py-2 [&_th]:pr-4 [&_th]:text-left [&_th]:font-medium [&_th]:text-foreground ' +
      '[&_td]:border-b [&_td]:border-border [&_td]:py-2 [&_td]:pr-4 [&_td]:align-top ' +
      className
    }
  >
    {children}
  </div>
);

export default Prose;
