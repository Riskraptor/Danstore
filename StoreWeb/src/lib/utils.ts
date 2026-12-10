import { type ClassValue, clsx } from 'clsx';
import { twMerge } from 'tailwind-merge';
import { notify } from './notify';

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs));
}

/**
 * Copies text without saying anything: the async Clipboard API where it
 * exists (secure contexts), execCommand elsewhere. Resolves to whether it
 * worked; never throws, even when the browser refuses.
 */
export async function writeClipboard(text: string): Promise<boolean> {
  if (!text) return false;

  try {
    if (navigator.clipboard && window.isSecureContext) {
      await navigator.clipboard.writeText(text);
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
    try {
      textArea.select();
      return document.execCommand('copy');
    } finally {
      textArea.remove();
    }
  } catch {
    return false;
  }
}

/**
 * Copies text and toasts the outcome. Returns whether the copy succeeded,
 * so callers only show "copied" when it did.
 */
export async function copyToClipboard(text: string, successMessage = 'Copied to clipboard'): Promise<boolean> {
  if (!text) return false;
  if (await writeClipboard(text)) {
    notify.success(successMessage);
    return true;
  }
  notify.error('Could not copy. Select the text and copy it manually.');
  return false;
}
