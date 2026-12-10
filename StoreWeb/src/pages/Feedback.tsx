import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useSearchParams } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { fieldLabelClass } from '@/lib/toolStyles';
import {
  APP_REASONS,
  CONTACT_MAX,
  MESSAGE_MAX,
  buildReport,
  sendReport,
  whatsappFallback,
  type AppReason,
  type FeedbackKind,
  type FeedbackPayload,
  type SendFailure,
} from '@/lib/feedback';
import { cn } from '@/lib/utils';

type Choice = 'problem' | 'app-suggestion' | 'idea';

const CHOICES: { value: Choice; label: string }[] = [
  { value: 'problem', label: 'Report a problem' },
  { value: 'app-suggestion', label: 'Suggest an app' },
  { value: 'idea', label: 'Suggest an idea' },
];

const FIELD_TEXT: Record<Choice, { label: string; hint: string }> = {
  problem: { label: 'What happened?', hint: 'Tell us what you saw and what you expected.' },
  'app-suggestion': { label: 'Why would it be a good fit?', hint: 'A line or two about what the app does is plenty.' },
  idea: { label: 'Your idea', hint: 'What would make DanStore better for you?' },
};

/** Failures where the report may not have reached us at all, so WhatsApp is offered. */
const CANNOT_DELIVER: SendFailure[] = ['not-set-up', 'github-refused', 'github-down', 'offline'];

const choiceFromType = (type: string | null): Choice =>
  type === 'suggest' ? 'app-suggestion' : type === 'idea' ? 'idea' : 'problem';

const textareaClass =
  'block min-h-32 w-full rounded-sm border border-input bg-control px-3 py-2 text-base transition-[border-color,box-shadow] placeholder:text-muted-foreground/80 focus-visible:border-ring focus-visible:outline-none focus-visible:ring-[3px] focus-visible:ring-ring/20 md:text-sm';

type Status =
  | { state: 'editing' }
  | { state: 'sending' }
  | { state: 'sent' }
  | { state: 'failed'; reason: SendFailure; message: string; payload: FeedbackPayload };

const Feedback = () => {
  const [params] = useSearchParams();
  // The prerendered page has no query string; a visit with one is drawn
  // fresh by the browser (see canHydrate), so reading it here is safe.
  const [choice, setChoice] = useState<Choice>(() => choiceFromType(params.get('type')));
  const [productId] = useState(() => (params.get('type') === 'app' ? params.get('id')?.trim() ?? '' : ''));
  const [appFromLink] = useState(() => (params.get('type') === 'app' && params.get('id') ? params.get('name')?.trim() ?? '' : ''));
  const [suggestedName, setSuggestedName] = useState(() => (params.get('type') === 'suggest' ? params.get('q')?.trim() ?? '' : ''));
  const [reason, setReason] = useState<AppReason | undefined>(undefined);
  const [message, setMessage] = useState('');
  const [contact, setContact] = useState('');
  const [website, setWebsite] = useState('');
  const [reportId, setReportId] = useState(() => crypto.randomUUID());
  const [status, setStatus] = useState<Status>({ state: 'editing' });
  const thanksRef = useRef<HTMLHeadingElement>(null);

  const aboutApp = choice === 'problem' && !!productId;
  const kind: FeedbackKind = aboutApp ? 'app-report' : choice;
  const text = FIELD_TEXT[choice];
  const sending = status.state === 'sending';

  useEffect(() => {
    if (status.state === 'sent') thanksRef.current?.focus();
  }, [status.state]);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (sending) return;
    setStatus({ state: 'sending' });
    const payload = buildReport({
      kind,
      message,
      contact,
      reason: aboutApp ? reason : undefined,
      productId: aboutApp ? productId : undefined,
      appName: aboutApp ? appFromLink : suggestedName,
      website,
      reportId,
    });
    const result = await sendReport(payload);
    if (result.ok) setStatus({ state: 'sent' });
    else setStatus({ state: 'failed', reason: result.reason, message: result.message, payload });
  };

  const sendAnother = () => {
    setMessage('');
    setReason(undefined);
    setReportId(crypto.randomUUID());
    setStatus({ state: 'editing' });
  };

  return (
    <PageLayout breadcrumbs={[{ name: 'Send feedback', path: '/feedback' }]}>
      <SEO
        title="Send feedback"
        description="Report a problem with DanStore or an app, suggest an app to add, or share an idea."
        path="/feedback"
        jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'Send feedback', path: '/feedback' }])}
      />
      <h1 className="mb-2 text-title font-semibold text-foreground">Send feedback</h1>
      <p className="mb-6 max-w-[68ch] text-[0.9375rem] leading-7 text-foreground/85">
        Report a problem, suggest an app, or share an idea. A person reads every message.
      </p>

      {status.state === 'sent' ? (
        <div className="fluent-card max-w-[68ch] p-5" role="status">
          <h2 ref={thanksRef} tabIndex={-1} className="text-subtitle font-semibold text-foreground focus-visible:outline-none">
            Thanks, it’s on its way to the DanStore team.
          </h2>
          <p className="mt-2 text-[0.9375rem] text-muted-foreground">
            {contact.trim() ? 'If we need to know more, we’ll write to the email you gave.' : 'We read everything, but we can’t reply without an email.'}
          </p>
          <Button variant="outline" className="mt-4" onClick={sendAnother}>
            Send another
          </Button>
        </div>
      ) : (
        <form onSubmit={submit} className="fluent-card max-w-[68ch] space-y-5 p-5" noValidate>
          <div role="group" aria-label="What would you like to send?" className="inline-flex max-w-full flex-wrap gap-0.5 rounded-sm border border-input bg-control p-0.5">
            {CHOICES.map((c) => {
              const selected = c.value === choice;
              return (
                <button
                  key={c.value}
                  type="button"
                  aria-pressed={selected}
                  onClick={() => setChoice(c.value)}
                  className={cn(
                    'rounded-[3px] px-3.5 text-sm transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
                    selected ? 'bg-accent font-semibold text-foreground' : 'text-muted-foreground hover:bg-accent/60 hover:text-foreground',
                  )}
                >
                  {c.label}
                </button>
              );
            })}
          </div>

          {aboutApp && (
            <fieldset className="space-y-2">
              <legend className={fieldLabelClass}>About {appFromLink || 'this app'}</legend>
              {APP_REASONS.map((r) => (
                <label key={r.value} className="flex cursor-pointer items-center gap-2.5 text-[0.9375rem] text-foreground">
                  <input
                    type="radio"
                    name="reason"
                    value={r.value}
                    checked={reason === r.value}
                    onChange={() => setReason(r.value)}
                    className="h-4 w-4 accent-primary"
                  />
                  {r.label}
                </label>
              ))}
            </fieldset>
          )}

          {choice === 'app-suggestion' && (
            <div>
              <label htmlFor="feedback-app" className={fieldLabelClass}>
                App name
              </label>
              <Input id="feedback-app" value={suggestedName} maxLength={120} onChange={(e) => setSuggestedName(e.target.value)} autoComplete="off" />
            </div>
          )}

          <div>
            <label htmlFor="feedback-message" className={fieldLabelClass}>
              {text.label}
            </label>
            <textarea
              id="feedback-message"
              value={message}
              maxLength={MESSAGE_MAX}
              onChange={(e) => setMessage(e.target.value)}
              aria-describedby="feedback-count"
              className={textareaClass}
              placeholder={text.hint}
            />
            <p id="feedback-count" className="mt-1 text-right text-caption text-muted-foreground">
              {message.length} / {MESSAGE_MAX}
            </p>
          </div>

          <div>
            <label htmlFor="feedback-contact" className={fieldLabelClass}>
              Your email (only if you’d like a reply)
            </label>
            <Input
              id="feedback-contact"
              type="email"
              value={contact}
              maxLength={CONTACT_MAX}
              onChange={(e) => setContact(e.target.value)}
              autoComplete="email"
            />
          </div>

          {/* The honeypot: people never see it, so it stays empty for them. */}
          <div aria-hidden="true" className="absolute -left-[10000px] top-auto h-px w-px overflow-hidden">
            <label>
              Leave this empty
              <input type="text" name="website" tabIndex={-1} autoComplete="off" value={website} onChange={(e) => setWebsite(e.target.value)} />
            </label>
          </div>

          {status.state === 'failed' && (
            <div className="space-y-3">
              <p role="alert" className="text-[0.9375rem] text-destructive">
                {status.message}
              </p>
              {CANNOT_DELIVER.includes(status.reason) && (
                <div>
                  <p className="text-[0.9375rem] text-foreground">We couldn’t send it right now. You can send it on WhatsApp instead</p>
                  <Button asChild variant="outline" className="mt-2">
                    <a href={whatsappFallback(status.payload)} target="_blank" rel="noopener noreferrer">
                      Send on WhatsApp
                    </a>
                  </Button>
                </div>
              )}
            </div>
          )}

          <Button type="submit" disabled={sending || !message.trim()}>
            {sending ? 'Sending' : 'Send'}
          </Button>
        </form>
      )}
    </PageLayout>
  );
};

export default Feedback;
