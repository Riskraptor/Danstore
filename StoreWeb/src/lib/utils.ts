import { type ClassValue, clsx } from 'clsx';
import { twMerge } from 'tailwind-merge';
import { toast } from 'sonner';

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs));
}

// Safe clipboard copy that works in HTTP (fallback to execCommand)
export async function copyToClipboard(text: string) {
  if (!text) return;

  try {
    // Try modern API first (works on HTTPS / Localhost)
    if (navigator.clipboard && window.isSecureContext) {
      await navigator.clipboard.writeText(text);
      toast.success("Copied to clipboard");
      return;
    }
  } catch (err) {
    // Fallthrough to legacy
  }

  // Fallback for HTTP (deprecated but works)
  try {
    const textArea = document.createElement("textarea");
    textArea.value = text;

    // Ensure it's not visible
    textArea.style.position = "fixed";
    textArea.style.left = "-9999px";
    textArea.style.top = "0";
    document.body.appendChild(textArea);

    textArea.focus();
    textArea.select();

    const successful = document.execCommand('copy');
    document.body.removeChild(textArea);

    if (successful) {
      toast.success("Copied to clipboard");
    } else {
      toast.error("Failed to copy");
    }
  } catch (err) {
    toast.error("Failed to copy to clipboard");
  }
}
