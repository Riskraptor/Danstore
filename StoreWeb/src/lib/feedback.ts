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

export const buildReport = (form: FeedbackForm): FeedbackPayload => {
  const payload: FeedbackPayload = {
    reportId: form.reportId || crypto.randomUUID(),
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

const OFFLINE_MESSAGE = 'We couldn’t reach DanStore. Check your connection and try again.';
const DOWN_MESSAGE = 'We couldn’t send it right now.';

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

  const named = FAILURES.find((f) => f === body?.error);
  const reason: SendFailure = named ?? (response.status === 400 ? 'invalid' : response.status === 429 ? 'too-many' : 'github-down');
  const result: SendResult = { ok: false, reason, message: body?.message || DOWN_MESSAGE };
  if (reason === 'too-many') {
    const header = Number(response.headers.get('Retry-After'));
    const seconds = body?.retryAfterSeconds ?? (Number.isFinite(header) && header > 0 ? header : undefined);
    if (seconds) result.retryAfterSeconds = seconds;
  }
  return result;
};

/** A WhatsApp chat with the report already typed in: the kind, the app and the message. Never a log. */
export const whatsappFallback = (payload: FeedbackPayload): string => {
  const lines = [`DanStore | ${KIND_LABEL[payload.kind]}`];
  if (payload.appName) lines.push(`App: ${payload.appName}`);
  lines.push('', payload.message);
  return `${SITE.whatsappUrl}?text=${encodeURIComponent(lines.join('\n'))}`;
};
