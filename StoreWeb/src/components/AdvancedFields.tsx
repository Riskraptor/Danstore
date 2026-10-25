import { useEffect, useState, type ReactNode } from 'react';
import { ChevronRight } from 'lucide-react';

interface AdvancedFieldsProps {
  id: string;
  /** Open from the start: a setting in it differs from the default. */
  forceOpen?: boolean;
  /** The current settings, shown while closed. */
  summary: string;
  children: ReactNode;
}

/**
 * Settings most visitors never need (the identifier type, which is detected
 * from what they paste, and Microsoft's internal Store environments), kept
 * out of the way behind one button.
 */
export const AdvancedFields = ({ id, forceOpen = false, summary, children }: AdvancedFieldsProps) => {
  const [open, setOpen] = useState(forceOpen);
  useEffect(() => {
    if (forceOpen) setOpen(true);
  }, [forceOpen]);

  return (
    <div>
      <button
        type="button"
        onClick={() => setOpen((v) => !v)}
        aria-expanded={open}
        aria-controls={id}
        className="flex w-full items-center gap-1.5 rounded text-left text-[0.8125rem] font-medium text-muted-foreground transition-colors hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
      >
        <ChevronRight className={`h-3.5 w-3.5 shrink-0 transition-transform duration-200 ${open ? 'rotate-90' : ''}`} aria-hidden="true" />
        Advanced options
        {!open && <span className="min-w-0 truncate font-normal">· {summary}</span>}
      </button>
      {open && (
        <div id={id} className="mt-3 space-y-4">
          {children}
        </div>
      )}
    </div>
  );
};

export default AdvancedFields;
