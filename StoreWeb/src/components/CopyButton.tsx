import { useEffect, useRef, useState } from 'react';
import { Check, Copy } from 'lucide-react';
import { cn, copyToClipboard } from '@/lib/utils';

interface CopyButtonProps {
  value: string;
  /** Accessible name, e.g. "Copy SHA-1". */
  label: string;
  className?: string;
  /** Show the label next to the icon instead of only to screen readers. */
  showLabel?: boolean;
}

/** Copies a value and confirms with a checkmark. Always visible: hover-only controls are unreachable on touch screens. */
export const CopyButton = ({ value, label, className, showLabel = false }: CopyButtonProps) => {
  const [copied, setCopied] = useState(false);
  const timer = useRef<number>();
  useEffect(() => () => window.clearTimeout(timer.current), []);

  const copy = async () => {
    if (await copyToClipboard(value)) {
      setCopied(true);
      window.clearTimeout(timer.current);
      timer.current = window.setTimeout(() => setCopied(false), 1800);
    }
  };

  return (
    <button
      type="button"
      onClick={copy}
      title={label}
      aria-label={showLabel ? undefined : label}
      className={cn(
        'inline-flex shrink-0 items-center justify-center gap-1.5 rounded-md text-muted-foreground transition-colors hover:bg-muted hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
        showLabel ? 'h-8 px-2.5 text-xs font-medium' : 'h-7 w-7',
        className,
      )}
    >
      {copied ? <Check className="h-3.5 w-3.5 text-success" aria-hidden="true" /> : <Copy className="h-3.5 w-3.5" aria-hidden="true" />}
      {showLabel && <span>{copied ? 'Copied' : label}</span>}
    </button>
  );
};

export default CopyButton;
