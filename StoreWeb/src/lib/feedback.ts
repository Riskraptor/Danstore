import { SITE } from '@/lib/site';

/** The three choices on the page, plus the app report that "Report a problem" turns into from a product page. */
export type FeedbackKind = 'app-report' | 'problem' | 'app-suggestion' | 'idea';
export type AppReason = 'wont-install' | 'wrong-info' | 'harmful' | 'other';

export const APP_REASONS: { value: AppReason; label: string }[] = [
  { value: 'wont-install', label: 'It won’t install' },
  { value: 'wrong-info', label: 'The information is wrong' },
  { value: 'harmful', label: 'It looks harmful or fake' },
  { value: 'other', label: 'Something else' },
];

export const KIND_LABEL: Record<FeedbackKind, string> = {
  'app-report': 'Report a problem',
  problem: 'Report a problem',
  'app-suggestion': 'Suggest an app',
  idea: 'Suggest an idea',
};

export const MESSAGE_MIN = 10;
export const MESSAGE_MAX = 4000;
export const CONTACT_MAX = 200;

export interface FeedbackForm {
  kind: FeedbackKind;
  message: string;
  contact?: string;
  reason?: AppReason;
  productId?: string;
  appName?: string;
  /** The honeypot. People leave it empty. */
  website?: string;
  /** One per form; keep it between tries so the team never gets the same report twice. */
  reportId?: string;
}

/** What the backend takes (StoreAPI/Feedback). The site never sends versions, error codes or logs. */
export interface FeedbackPayload {
  reportId: string;
  kind: FeedbackKind;
  message: string;
  source: 'web';
  website: string;
  contact?: string;
  reason?: AppReason;
  productId?: string;
  appName?: string;
}

export type SendFailure = 'invalid' | 'too-many' | 'not-set-up' | 'github-refused' | 'github-down' | 'offline';

export type SendResult =
  | { ok: true }
  | { ok: false; reason: SendFailure; message: string; retryAfterSeconds?: number };

/** A random version-4 id. Older browsers lack crypto.randomUUID, so build one from random bytes there. */
export const newReportId = (): string => {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID();
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0'));
  return `${hex.slice(0, 4).join('')}-${hex.slice(4, 6).join('')}-${hex.slice(6, 8).join('')}-${hex.slice(8, 10).join('')}-${hex.slice(10).join('')}`;
};

export const buildReport = (form: FeedbackForm): FeedbackPayload => {
  const payload: FeedbackPayload = {
    reportId: form.reportId || newReportId(),
    kind: form.kind,
    message: form.message.trim(),
    source: 'web',
    website: form.website ?? '',
  };
  const contact = form.contact?.trim();
  if (contact) payload.contact = contact;
  const appName = form.appName?.trim();
  if (form.kind === 'app-report') {
    if (form.reason) payload.reason = form.reason;
    if (form.productId) payload.productId = form.productId;
    if (appName) payload.appName = appName;
  } else if (form.kind === 'app-suggestion' && appName) {
    payload.appName = appName;
  }
  return payload;
};

const FAILURES: SendFailure[] = ['invalid', 'too-many', 'not-set-up', 'github-refused', 'github-down'];

/** Offline gets its own words: WhatsApp needs a connection too, so trying again is the way. */
export const OFFLINE_MESSAGE = 'You seem to be offline. Check your connection and try again.';
/** The generic failure line, used when nothing better is known. */
const DOWN_MESSAGE = 'We couldn’t send that. Please try again in a moment.';
const TOO_MANY_MESSAGE = 'You’ve sent a lot of messages. Please wait a little and try again.';
const INVALID_MESSAGE = 'Something in the form isn’t right. Please check it and try again.';

export const sendReport = async (payload: FeedbackPayload): Promise<SendResult> => {
  let response: Response;
  try {
    response = await fetch('/api/feedback', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
    });
  } catch {
    return { ok: false, reason: 'offline', message: OFFLINE_MESSAGE };
  }

  let body: { ok?: boolean; error?: string; message?: string; retryAfterSeconds?: number } | null = null;
  try {
    body = await response.json();
  } catch {
    body = null;
  }

  if (response.ok && body?.ok) return { ok: true };

  // Only the backend's own codes carry words meant for visitors. Anything else
  // (the proxy's setup, origin or "unreachable" errors) is ours to phrase.
  const named = FAILURES.find((f) => f === body?.error);
  if (named) {
    const result: SendResult = {
      ok: false,
      reason: named,
      message: (typeof body?.message === 'string' && body.message.trim()) || (named === 'too-many' ? TOO_MANY_MESSAGE : DOWN_MESSAGE),
    };
    if (named === 'too-many') {
      const header = Number(response.headers.get('Retry-After'));
      const seconds = body?.retryAfterSeconds ?? (Number.isFinite(header) && header > 0 ? header : undefined);
      if (seconds) result.retryAfterSeconds = seconds;
    }
    return result;
  }
  // A 400 without one of the backend's codes still means the report itself was turned away,
  // not that it couldn't be delivered: no WhatsApp, just our own plain words.
  if (response.status === 400) return { ok: false, reason: 'invalid', message: INVALID_MESSAGE };
  if (response.status === 429) return { ok: false, reason: 'too-many', message: TOO_MANY_MESSAGE };
  return { ok: false, reason: 'github-down', message: DOWN_MESSAGE };
};

/** A WhatsApp chat with the report already typed in: the kind, the app and the message. Never a log. */
export const whatsappFallback = (payload: FeedbackPayload): string => {
  const lines = [`DanStore | ${KIND_LABEL[payload.kind]}`];
  if (payload.appName) lines.push(`App: ${payload.appName}`);
  lines.push('', payload.message);
  return `${SITE.whatsappUrl}?text=${encodeURIComponent(lines.join('\n'))}`;
};
