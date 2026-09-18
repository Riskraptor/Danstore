import * as DialogPrimitive from '@radix-ui/react-dialog';
import { X } from 'lucide-react';
import { DonationPanel } from './DonationPanel';

interface DonationDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

/**
 * The site-wide "Support DanStore" popup. Everything happens inside it:
 * the Ko-fi checkout is embedded, and the thank-you shows in place.
 */
export const DonationDialog = ({ open, onOpenChange }: DonationDialogProps) => (
  <DialogPrimitive.Root open={open} onOpenChange={onOpenChange}>
    <DialogPrimitive.Portal>
      <DialogPrimitive.Overlay className="fixed inset-0 z-50 bg-black/60 backdrop-blur-sm data-[state=open]:animate-in data-[state=closed]:animate-out data-[state=closed]:fade-out-0 data-[state=open]:fade-in-0" />
      <DialogPrimitive.Content
        aria-labelledby="donation-panel-title"
        aria-describedby={undefined}
        className="fixed left-1/2 top-1/2 z-50 w-[calc(100%-1.5rem)] max-w-md -translate-x-1/2 -translate-y-1/2 overflow-hidden rounded-2xl border border-border bg-card shadow-2xl outline-none duration-200 data-[state=open]:animate-in data-[state=closed]:animate-out data-[state=closed]:fade-out-0 data-[state=open]:fade-in-0 data-[state=closed]:zoom-out-95 data-[state=open]:zoom-in-95 data-[state=closed]:slide-out-to-left-1/2 data-[state=closed]:slide-out-to-top-[48%] data-[state=open]:slide-in-from-left-1/2 data-[state=open]:slide-in-from-top-[48%]"
        data-testid="donation-dialog"
      >
        <div className="max-h-[92vh] overflow-y-auto overscroll-contain">
          <DonationPanel onDone={() => onOpenChange(false)} />
        </div>
        <DialogPrimitive.Close className="absolute right-3.5 top-3.5 flex h-8 w-8 items-center justify-center rounded-full bg-muted/70 text-muted-foreground transition-colors hover:bg-muted hover:text-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-ring">
          <X className="h-4 w-4" aria-hidden="true" />
          <span className="sr-only">Close</span>
        </DialogPrimitive.Close>
      </DialogPrimitive.Content>
    </DialogPrimitive.Portal>
  </DialogPrimitive.Root>
);
