import { Link } from 'react-router-dom';
import { ArrowRight } from 'lucide-react';

export interface ToolExample {
  label: string;
  /** The identifier, shown in monospace beside the label. */
  value: string;
  to: string;
}

/**
 * What a tool shows before anything has been looked up: what it does, and a
 * few real lookups to try. A blank panel teaches nothing.
 */
export const ToolExamples = ({ title, description, examples }: { title: string; description: string; examples: ToolExample[] }) => (
  <div className="rounded-lg border border-border bg-muted/30 p-5 sm:p-6">
    <h2 className="text-[0.9375rem] font-medium text-foreground">{title}</h2>
    <p className="mt-1.5 max-w-xl text-sm leading-relaxed text-muted-foreground">{description}</p>
    <h3 className="mt-6 text-[0.8125rem] font-medium text-foreground">Try one</h3>
    <ul className="mt-2 divide-y divide-border overflow-hidden rounded-md border border-border bg-card">
      {examples.map((example) => (
        <li key={example.to}>
          <Link
            to={example.to}
            className="group flex items-center gap-3 px-3.5 py-2.5 transition-colors hover:bg-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring"
          >
            <span className="min-w-0 flex-1 truncate text-sm text-foreground">{example.label}</span>
            <span className="hidden truncate font-mono text-xs text-muted-foreground sm:block">{example.value}</span>
            <ArrowRight className="h-3.5 w-3.5 shrink-0 text-muted-foreground transition-transform group-hover:translate-x-0.5" aria-hidden="true" />
          </Link>
        </li>
      ))}
    </ul>
  </div>
);
