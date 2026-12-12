import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useLocation, useSearchParams } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { fieldLabelClass } from '@/lib/toolStyles';
import {
  APP_REASONS,
  CONTACT_MAX,
  MESSAGE_MAX,
  MESSAGE_MIN,
  OFFLINE_MESSAGE,
  buildReport,
  newReportId,
  sendReport,
  whatsappFallback,
  type AppReason,
  type FeedbackKind,
  type SendFailure,
} from '@/lib/feedback';
import { cn } from '@/lib/utils';

type Choice = 'problem' | 'app-suggestion' | 'idea';

const CHOICES: { value: Choice; label: string }[] = [
  { value: 'problem', label: 'Report a problem' },
  { value: 'app-suggestion', label: 'Suggest an app' },
  { value: 'idea', label: 'Suggest an idea' },
];

// The same labels as the app's feedback dialog.
const FIELD_TEXT: Record<Choice, { label: string; hint: string }> = {
  problem: { label: 'What happened?', hint: 'Tell us what you saw and what you expected.' },
  'app-suggestion': { label: 'Why would you like it?', hint: 'A line or two about what the app does is plenty.' },
  idea: { label: 'Your idea', hint: 'What would make DanStore better for you?' },
};

/**
 * Failures where the report may not have reached us at all, so WhatsApp is offered.
 * Not offline: WhatsApp needs a connection too, so that one says to try again.
 */
const CANNOT_DELIVER: SendFailure[] = ['not-set-up', 'github-refused', 'github-down'];

const choiceFromType = (type: string | null): Choice =>
  type === 'suggest' ? 'app-suggestion' : type === 'idea' ? 'idea' : 'problem';

const textareaClass =
  'block min-h-32 w-full rounded-sm border border-input bg-control px-3 py-2 text-base transition-[border-color,box-shadow] placeholder:text-muted-foreground/80 focus-visible:border-ring focus-visible:outline-none focus-visible:ring-[3px] focus-visible:ring-ring/20 md:text-sm';

type Status =
  | { state: 'editing' }
  | { state: 'sending' }
  | { state: 'sent' }
  | { state: 'failed'; reason: SendFailure; message: string };

/** The form, filled in from the link it was opened with. */
const FeedbackForm = () => {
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
  const [reportId, setReportId] = useState(() => newReportId());
  const [status, setStatus] = useState<Status>({ state: 'editing' });
  const thanksRef = useRef<HTMLHeadingElement>(null);
  const inFlight = useRef(false);

  const aboutApp = choice === 'problem' && !!productId;
  const kind: FeedbackKind = aboutApp ? 'app-report' : choice;
  const text = FIELD_TEXT[choice];
  const sending = status.state === 'sending';
  const tooLong = message.length > MESSAGE_MAX;
  // Counted as the server counts it, without the spaces at either end.
  const written = message.trim().length;
  const tooShort = written > 0 && written < MESSAGE_MIN;
  const offline = status.state === 'failed' && status.reason === 'offline';
  const cannotDeliver = status.state === 'failed' && CANNOT_DELIVER.includes(status.reason);

  // Built from the form as it is now, so edits made after a failure are kept.
  const currentReport = () =>
    buildReport({
      kind,
      message,
      contact,
      reason: aboutApp ? reason : undefined,
      productId: aboutApp ? productId : undefined,
      appName: aboutApp ? appFromLink : suggestedName,
      website,
      reportId,
    });

  useEffect(() => {
    if (status.state === 'sent') thanksRef.current?.focus();
  }, [status.state]);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (inFlight.current || tooLong || written < MESSAGE_MIN) return;
    inFlight.current = true;
    setStatus({ state: 'sending' });
    const result = await sendReport(currentReport());
    inFlight.current = false;
    if (result.ok) setStatus({ state: 'sent' });
    else setStatus({ state: 'failed', reason: result.reason, message: result.message });
  };

  const sendAnother = () => {
    setMessage('');
    setReason(undefined);
    setReportId(newReportId());
    setStatus({ state: 'editing' });
  };

  const describedBy = tooShort ? 'feedback-short feedback-count' : 'feedback-count';

  return status.state === 'sent' ? (
    <div className="fluent-card max-w-[68ch] p-5" role="status">
      <h2 ref={thanksRef} tabIndex={-1} className="text-subtitle font-semibold text-foreground focus-visible:outline-none">
        Thanks, your message is on its way.
      </h2>
      <p className="mt-2 text-[0.9375rem] text-muted-foreground">
        {contact.trim() ? 'If we need to know more, we’ll write to the email you gave.' : 'We read everything, but we can’t reply without an email.'}
      </p>
      <Button variant="outline" className="mt-4" onClick={sendAnother}>
        Send another
      </Button>
    </div>
  ) : (
    <form onSubmit={submit} className="fluent-card max-w-[68ch] space-y-5 p-4 sm:p-5" noValidate>
      <div role="group" aria-label="What would you like to send?" className="flex w-full gap-0.5 rounded-sm sm:inline-flex sm:w-auto border border-input bg-control p-0.5">
        {CHOICES.map((c) => {
          const selected = c.value === choice;
          return (
            <button
              key={c.value}
              type="button"
              aria-pressed={selected}
              onClick={() => setChoice(c.value)}
              // On a narrow phone a label may take two lines rather than be cut off ("Report a problem" at 360 px).
              className={cn(
                'min-w-0 flex-1 rounded-[3px] px-1 py-1 text-[0.8125rem] leading-tight transition-colors sm:flex-none sm:whitespace-nowrap sm:px-3.5 sm:py-0 sm:text-sm sm:leading-normal focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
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
          onChange={(e) => setMessage(e.target.value)}
          aria-describedby={describedBy}
          className={textareaClass}
          placeholder={text.hint}
        />
        <div className="mt-1 flex items-start gap-3">
          {/* Shown only once something is typed, so an empty form isn't told off. */}
          {tooShort && (
            <p id="feedback-short" className="text-caption text-muted-foreground">
              Please write at least {MESSAGE_MIN} characters.
            </p>
          )}
          <p id="feedback-count" className={cn('ml-auto shrink-0 text-right text-caption', tooLong ? 'text-destructive' : 'text-muted-foreground')}>
            {message.length.toLocaleString('en-US')} / {MESSAGE_MAX.toLocaleString('en-US')}
          </p>
        </div>
        {tooLong && (
          <p role="alert" className="mt-1 text-[0.9375rem] text-destructive">
            Please keep your message under {MESSAGE_MAX.toLocaleString('en-US')} characters (you have {message.length.toLocaleString('en-US')}).
          </p>
        )}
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

      {status.state === 'failed' &&
        (offline ? (
          <p role="alert" className="text-[0.9375rem] text-foreground">
            {OFFLINE_MESSAGE}
          </p>
        ) : cannotDeliver ? (
          <p role="alert" className="text-[0.9375rem] text-foreground">
            We couldn’t send it just now. You can try again, or send it on WhatsApp instead.
          </p>
        ) : (
          <p role="alert" className="text-[0.9375rem] text-destructive">
            {status.message}
          </p>
        ))}

      <div className="flex flex-wrap items-center gap-3">
        <Button type="submit" disabled={sending || written < MESSAGE_MIN || tooLong}>
          {sending ? 'Sending…' : offline || cannotDeliver ? 'Try again' : 'Send'}
        </Button>
        {cannotDeliver && (
          <Button asChild variant="outline">
            <a href={whatsappFallback(currentReport())} target="_blank" rel="noopener noreferrer">
              Send on WhatsApp
            </a>
          </Button>
        )}
      </div>
    </form>
  );
};

const Feedback = () => {
  // A new link (the footer's "Send feedback" while a report about an app is
  // open, say) starts a new form: nothing carries over from the old one.
  const { search } = useLocation();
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
      <FeedbackForm key={search} />
    </PageLayout>
  );
};

export default Feedback;
