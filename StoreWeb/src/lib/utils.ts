import { type ClassValue, clsx } from 'clsx';
import { twMerge } from 'tailwind-merge';
import { notify } from './notify';

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs));
}

/**
 * Copies text and toasts the outcome. Uses the async Clipboard API where it
 * exists (secure contexts) and falls back to execCommand elsewhere. Returns
 * whether the copy succeeded, so callers only show "copied" when it did.
 */
export async function copyToClipboard(text: string, successMessage = 'Copied to clipboard'): Promise<boolean> {
  if (!text) return false;

  try {
    if (navigator.clipboard && window.isSecureContext) {
      await navigator.clipboard.writeText(text);
      notify.success(successMessage);
      return true;
    }
  } catch {
    // Permission denied or unavailable: try the legacy path below.
  }

  try {
    const textArea = document.createElement('textarea');
    textArea.value = text;
    textArea.setAttribute('readonly', '');
    textArea.style.position = 'fixed';
    textArea.style.left = '-9999px';
    textArea.style.top = '0';
    document.body.appendChild(textArea);
    textArea.select();
    const successful = document.execCommand('copy');
    document.body.removeChild(textArea);
    if (successful) {
      notify.success(successMessage);
      return true;
    }
  } catch {
    // Fall through to the error toast.
  }
  notify.error('Could not copy. Select the text and copy it manually.');
  return false;
}
