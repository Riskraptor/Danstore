import { AlertCircle, ArrowLeft, Check, Copy, ExternalLink, Heart, Loader2, Wallet, X } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { QRCodeSVG } from 'qrcode.react';
import { useDonationConfig, useTrackDonation } from '@/hooks/useStoreApi';
import { useDonation } from '@/contexts/DonationContext';
import { Button } from './ui/button';

type DonationStep = 'amount' | 'wallet' | 'confirm' | 'status';

const FALLBACK_WALLET = import.meta.env.VITE_DONATION_WALLET_ADDRESS || '';
const ETHERSCAN_BASE_URL = import.meta.env.VITE_ETHERSCAN_BASE_URL || 'https://etherscan.io';
const ETHERSCAN_API_URL = import.meta.env.VITE_ETHERSCAN_API_URL || 'https://api.etherscan.io/api';
const ETHERSCAN_API_KEY = import.meta.env.VITE_ETHERSCAN_API_KEY || '';
const PRESET_AMOUNTS = [5, 15, 30, 75];
const STEP_LABELS = ['amount', 'wallet', 'confirm', 'status'];
const MAX_AMOUNT_USD = 100000;

const ENTRY_POINT_LABELS: Record<string, string> = {
  header: 'via header',
  footer: 'via footer',
  route: 'via direct link',
  limit: 'server upgrade fund',
};

export const DonationModal = () => {
  const { isDonationOpen, closeDonation, entryPoint } = useDonation();
  const [step, setStep] = useState<DonationStep>('amount');
  const [amountUsd, setAmountUsd] = useState(15);
  const [customAmount, setCustomAmount] = useState('');
  const [selectedWalletKey, setSelectedWalletKey] = useState('');
  const [copied, setCopied] = useState(false);
  const [txHash, setTxHash] = useState('');
  const [trackError, setTrackError] = useState('');
  const [verifyState, setVerifyState] = useState<'idle' | 'pending' | 'confirmed' | 'failed'>('idle');
  const [verifyMessage, setVerifyMessage] = useState('');
  const { data, isLoading, isError, isFetching, refetch } = useDonationConfig();
  const trackDonation = useTrackDonation();
  const dialogRef = useRef<HTMLDivElement>(null);
  const copyTimerRef = useRef<number>();

  const wallets = useMemo(() => {
    const apiWallets = data?.wallets ?? [];
    if (apiWallets.length > 0) return apiWallets;
    if (!FALLBACK_WALLET) return [];
    return [{ currency: 'USDT', address: FALLBACK_WALLET, network: 'ERC20' }];
  }, [data?.wallets]);

  const selectedWallet = useMemo(() => {
    if (!wallets.length) return undefined;
    const found = wallets.find((wallet) => `${wallet.currency}-${wallet.network ?? 'native'}-${wallet.address}` === selectedWalletKey);
    return found ?? wallets[0];
  }, [wallets, selectedWalletKey]);

  const isEvmNetwork = useMemo(() => {
    const network = selectedWallet?.network?.toUpperCase();
    return network === 'ERC20' || network === 'ETH';
  }, [selectedWallet?.network]);

  const normalizedTxHash = useMemo(
    () => (/^0x[a-fA-F0-9]{64}$/.test(txHash) ? txHash : ''),
    [txHash]
  );
  const txHashUrl = normalizedTxHash ? `${ETHERSCAN_BASE_URL.replace(/\/$/, '')}/tx/${normalizedTxHash}` : '';

  useEffect(() => {
    if (!isDonationOpen) return;
    setStep('amount');
    setCopied(false);
    setTxHash('');
    setTrackError('');
    setVerifyState('idle');
    setVerifyMessage('');
    if (wallets.length > 0) {
      const firstWallet = wallets[0];
      setSelectedWalletKey(`${firstWallet.currency}-${firstWallet.network ?? 'native'}-${firstWallet.address}`);
    }
  }, [isDonationOpen, wallets]);

  // Escape closes the dialog, Tab is trapped inside it, the page behind must
  // not scroll, and focus returns to whatever opened the dialog on close.
  useEffect(() => {
    if (!isDonationOpen) return;
    const previouslyFocused = document.activeElement as HTMLElement | null;

    const focusableIn = (root: HTMLElement) =>
      Array.from(
        root.querySelectorAll<HTMLElement>(
          'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'
        )
      ).filter((el) => el.offsetParent !== null || el === document.activeElement);

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        closeDonation();
        return;
      }
      if (e.key !== 'Tab' || !dialogRef.current) return;
      const focusable = focusableIn(dialogRef.current);
      if (focusable.length === 0) {
        // Nothing tabbable yet (e.g. still loading) — keep focus on the dialog.
        e.preventDefault();
        dialogRef.current.focus();
        return;
      }
      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      const active = document.activeElement;
      if (e.shiftKey && (active === first || active === dialogRef.current)) {
        e.preventDefault();
        last.focus();
      } else if (!e.shiftKey && active === last) {
        e.preventDefault();
        first.focus();
      }
    };

    document.addEventListener('keydown', onKeyDown);
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    dialogRef.current?.focus();
    return () => {
      document.removeEventListener('keydown', onKeyDown);
      document.body.style.overflow = previousOverflow;
      // Return focus to the trigger so keyboard users don't land back at the
      // top of the document.
      previouslyFocused?.focus?.();
    };
  }, [isDonationOpen, closeDonation]);

  useEffect(() => () => window.clearTimeout(copyTimerRef.current), []);

  const verifyTransaction = useCallback(async (silent = false) => {
    if (!normalizedTxHash || !ETHERSCAN_API_KEY) return;
    if (!silent) {
      setVerifyState('pending');
      setVerifyMessage('Checking transaction status…');
    }
    try {
      const params = new URLSearchParams({
        module: 'transaction',
        action: 'gettxreceiptstatus',
        txhash: normalizedTxHash,
        apikey: ETHERSCAN_API_KEY,
      });
      const response = await fetch(`${ETHERSCAN_API_URL}?${params.toString()}`);
      const result = await response.json();
      if (result?.result?.status === '1') {
        setVerifyState('confirmed');
        setVerifyMessage('Transaction confirmed on-chain.');
      } else {
        setVerifyState('failed');
        setVerifyMessage('Still pending or not found yet. Please try again shortly.');
      }
    } catch {
      setVerifyState('failed');
      setVerifyMessage('Could not verify on Etherscan right now.');
    }
  }, [normalizedTxHash]);

  useEffect(() => {
    if (!isDonationOpen || step !== 'status' || !normalizedTxHash || !isEvmNetwork || !ETHERSCAN_API_KEY) return;
    if (verifyState === 'confirmed') return; // stop polling once confirmed
    const interval = window.setInterval(() => {
      verifyTransaction(true);
    }, 15000);
    return () => window.clearInterval(interval);
  }, [isDonationOpen, step, normalizedTxHash, isEvmNetwork, verifyState, verifyTransaction]);

  if (!isDonationOpen) return null;

  const resolvedAmount = customAmount.trim() ? Number(customAmount) : amountUsd;
  const validAmount = Number.isFinite(resolvedAmount) && resolvedAmount > 0 && resolvedAmount <= MAX_AMOUNT_USD;
  const amountLabel = validAmount ? `$${resolvedAmount.toLocaleString()}` : '$—';
  const entryPointLabel = ENTRY_POINT_LABELS[entryPoint] ?? '';

  const handleCustomAmountChange = (value: string) => {
    // Keep only digits and a single decimal point.
    const sanitized = value.replace(/[^0-9.]/g, '');
    const parts = sanitized.split('.');
    setCustomAmount(parts.length > 2 ? `${parts[0]}.${parts.slice(1).join('')}` : sanitized);
  };

  const submitDonation = async () => {
    setTrackError('');
    try {
      await trackDonation.mutateAsync({
        amountUsd: validAmount ? resolvedAmount : undefined,
        method: selectedWallet ? `${selectedWallet.currency}${selectedWallet.network ? `-${selectedWallet.network}` : ''}` : 'unknown',
        message: normalizedTxHash ? `tx:${normalizedTxHash}` : undefined,
      });
    } catch {
      // The donor already sent funds — never block the thank-you screen
      // because the anonymous counter could not be reached.
      setTrackError('Heads up: we could not record your donation in our counter, but your transfer is unaffected.');
    }
    setStep('status');
    if (normalizedTxHash && isEvmNetwork && ETHERSCAN_API_KEY) {
      verifyTransaction();
    }
  };

  const handleCopy = async () => {
    if (!selectedWallet) return;
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(selectedWallet.address);
      } else {
        const textarea = document.createElement('textarea');
        textarea.value = selectedWallet.address;
        textarea.style.position = 'fixed';
        textarea.style.opacity = '0';
        document.body.appendChild(textarea);
        textarea.select();
        document.execCommand('copy');
        document.body.removeChild(textarea);
      }
      setCopied(true);
      window.clearTimeout(copyTimerRef.current);
      copyTimerRef.current = window.setTimeout(() => setCopied(false), 2000);
    } catch {
      setCopied(false);
    }
  };

  const stepIndex = STEP_LABELS.indexOf(step);

  return (
    <div className="fixed inset-0 z-[100] flex items-center justify-center p-3 sm:p-4">
      <div
        className="absolute inset-0 bg-black/70 backdrop-blur-sm animate-fade-in"
        onClick={closeDonation}
        aria-hidden="true"
      />
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby="donation-modal-title"
        tabIndex={-1}
        className="relative bg-card border border-border rounded-2xl shadow-2xl max-w-xl w-full p-4 sm:p-6 animate-scale-in max-h-[calc(100dvh-1.5rem)] overflow-y-auto focus:outline-none"
      >
        <div className="pointer-events-none absolute inset-0 overflow-hidden rounded-2xl" aria-hidden="true">
          <div className="absolute -top-16 -right-16 w-32 h-32 bg-primary/20 rounded-full blur-3xl" />
          <div className="absolute -bottom-20 -left-20 w-40 h-40 bg-accent/20 rounded-full blur-3xl" />
        </div>

        <div className="relative mb-5">
          <div className="flex items-center justify-between gap-2 mb-4">
            <div className="inline-flex items-center gap-2 rounded-full border border-border bg-muted/40 px-3 py-1 text-xs text-muted-foreground">
              <Heart className="h-3.5 w-3.5 text-destructive" />
              <span>Support DanStore</span>
              {entryPointLabel && (
                <span className="text-[10px] uppercase tracking-wide text-primary">{entryPointLabel}</span>
              )}
            </div>
            <div className="flex items-center gap-1">
              {step !== 'amount' && step !== 'status' && (
                <Button
                  onClick={() => setStep(step === 'confirm' ? 'wallet' : 'amount')}
                  variant="ghost"
                  className="h-8 px-2"
                >
                  <ArrowLeft className="h-4 w-4 mr-1" /> Back
                </Button>
              )}
              <Button
                onClick={closeDonation}
                variant="ghost"
                className="h-8 w-8 p-0 shrink-0"
                aria-label="Close donation dialog"
              >
                <X className="h-4 w-4" />
              </Button>
            </div>
          </div>

          <h2 id="donation-modal-title" className="text-lg sm:text-xl font-bold tracking-tight text-gradient">
            Fast, secure donation flow
          </h2>
          <p className="mt-1 text-xs text-muted-foreground">
            <span className="font-medium text-foreground">Step {stepIndex + 1} of 4</span>
            <span aria-hidden="true"> · {STEP_LABELS.join(' → ')}</span>
          </p>
          {/* Announced to screen readers whenever the step changes. */}
          <p className="sr-only" aria-live="polite">
            Step {stepIndex + 1} of 4: {STEP_LABELS[stepIndex] ?? ''}
          </p>
          <div
            className="mt-2.5 h-1.5 rounded-full bg-muted overflow-hidden"
            role="progressbar"
            aria-valuemin={1}
            aria-valuemax={4}
            aria-valuenow={stepIndex + 1}
            aria-label={`Donation step ${stepIndex + 1} of 4`}
          >
            <div
              className="h-full bg-gradient-primary transition-all duration-300"
              style={{ width: `${((stepIndex + 1) / 4) * 100}%` }}
            />
          </div>
        </div>

        {isLoading && (
          <div className="py-12 flex flex-col items-center justify-center text-center">
            <Loader2 className="h-7 w-7 animate-spin text-primary mb-3" />
            <p className="text-sm text-muted-foreground">Preparing donation options…</p>
          </div>
        )}

        {!isLoading && step === 'amount' && (
          <div className="space-y-4 animate-fade-in-up">
            {isError && (
              <div className="rounded-xl border border-warning/40 bg-warning/10 p-3 text-xs flex items-start gap-2" role="status">
                {isFetching
                  ? <Loader2 className="h-4 w-4 mt-0.5 shrink-0 animate-spin" />
                  : <AlertCircle className="h-4 w-4 mt-0.5 shrink-0" />}
                <div>
                  {isFetching
                    ? 'The server is waking up — retrying automatically…'
                    : 'Could not load donation options from the server.'}
                  {!isFetching && (
                    <button onClick={() => refetch()} className="ml-1 underline font-medium">Retry now</button>
                  )}
                </div>
              </div>
            )}
            {data?.customMessage && (
              <p className="text-xs text-muted-foreground italic">“{data.customMessage}”</p>
            )}
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2">
              {PRESET_AMOUNTS.map((preset) => (
                <Button
                  key={preset}
                  type="button"
                  variant={amountUsd === preset && !customAmount ? 'default' : 'outline'}
                  className="relative h-11 rounded-xl transition-transform hover:-translate-y-0.5"
                  aria-pressed={amountUsd === preset && !customAmount}
                  onClick={() => {
                    setCustomAmount('');
                    setAmountUsd(preset);
                  }}
                >
                  ${preset}
                  {preset === 15 && (
                    <span className="absolute -top-2 left-1/2 -translate-x-1/2 rounded-full bg-gradient-primary px-1.5 py-px text-[9px] font-semibold uppercase tracking-wide text-white shadow-sm">
                      Popular
                    </span>
                  )}
                </Button>
              ))}
            </div>
            <label className="block text-sm">
              <span className="text-muted-foreground">Custom amount (USD)</span>
              <input
                value={customAmount}
                onChange={(e) => handleCustomAmountChange(e.target.value)}
                placeholder="e.g. 25"
                inputMode="decimal"
                className="mt-1 w-full rounded-xl border border-input bg-background px-3 py-2.5 text-sm focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </label>
            {!validAmount && (
              <p className="text-xs text-destructive" role="alert">
                Enter a valid amount between $1 and ${MAX_AMOUNT_USD.toLocaleString()}.
              </p>
            )}
            {!isError && wallets.length === 0 && (
              <p className="text-xs text-muted-foreground">
                Donation methods are not configured right now — please check back later.
              </p>
            )}
            <Button
              onClick={() => setStep('wallet')}
              disabled={!validAmount || wallets.length === 0}
              className="w-full h-11 rounded-xl bg-gradient-primary hover:opacity-95 disabled:opacity-60"
            >
              {wallets.length === 0 && isError ? 'Waiting for donation options…' : 'Continue'}
            </Button>
          </div>
        )}

        {!isLoading && step === 'wallet' && (
          <div className="space-y-3 animate-fade-in-up">
            {wallets.length === 0 ? (
              <div className="rounded-xl border border-warning/40 bg-warning/10 p-4 text-sm">
                <p className="font-medium text-warning-foreground">Donation methods are not currently available.</p>
                <p className="text-muted-foreground mt-1">Please retry later or contact the project maintainer.</p>
              </div>
            ) : (
              wallets.map((wallet) => {
                const walletKey = `${wallet.currency}-${wallet.network ?? 'native'}-${wallet.address}`;
                const active = walletKey === selectedWalletKey;
                return (
                  <button
                    key={walletKey}
                    type="button"
                    onClick={() => setSelectedWalletKey(walletKey)}
                    aria-pressed={active}
                    className={`w-full rounded-xl border p-3 text-left transition-all focus:outline-none focus:ring-2 focus:ring-ring ${active ? 'border-primary bg-primary/10' : 'border-border hover:border-primary/50'}`}
                  >
                    <div className="flex items-center justify-between gap-3">
                      <div className="flex items-center gap-3">
                        <span
                          aria-hidden="true"
                          className={`flex h-9 w-9 items-center justify-center rounded-full text-[11px] font-bold ${active ? 'bg-gradient-primary text-white' : 'bg-muted text-muted-foreground'}`}
                        >
                          {wallet.currency.slice(0, 4)}
                        </span>
                        <div>
                          <p className="text-sm font-semibold">{wallet.currency}</p>
                          <p className="text-xs text-muted-foreground">{wallet.network ?? 'Native network'}</p>
                        </div>
                      </div>
                      <div className="flex items-center gap-2">
                        {active && <Check className="h-4 w-4 text-primary" />}
                        <Wallet className="h-4 w-4 text-primary" />
                      </div>
                    </div>
                  </button>
                );
              })
            )}
            <Button onClick={() => setStep('confirm')} disabled={!selectedWallet} className="w-full h-11 rounded-xl bg-gradient-primary">
              Continue to confirmation
            </Button>
          </div>
        )}

        {!isLoading && step === 'confirm' && selectedWallet && (
          <div className="space-y-4 animate-fade-in-up">
            <div className="rounded-xl border border-border bg-muted/40 p-3">
              <p className="text-xs text-muted-foreground mb-1">Send {amountLabel} using</p>
              <p className="text-sm font-semibold">{selectedWallet.currency} {selectedWallet.network ? `(${selectedWallet.network})` : ''}</p>
              <div className="mt-3 flex justify-center">
                <div className="rounded-lg bg-white p-2.5 shadow-sm">
                  <QRCodeSVG value={selectedWallet.address} size={132} marginSize={0} aria-label="Wallet address QR code" />
                </div>
              </div>
              <div className="mt-3 flex items-center gap-2 rounded-lg border border-border bg-background p-2">
                <code className="flex-1 text-xs break-all">{selectedWallet.address}</code>
                <Button
                  onClick={handleCopy}
                  size="sm"
                  variant="ghost"
                  className="h-8 w-8 p-0 shrink-0"
                  aria-label={copied ? 'Address copied' : 'Copy wallet address'}
                >
                  {copied ? <Check className="h-4 w-4 text-success" /> : <Copy className="h-4 w-4" />}
                </Button>
              </div>
              {copied && <p className="text-xs text-success mt-2" role="status">✓ Address copied</p>}
              {isEvmNetwork && (
                <a
                  href={`${ETHERSCAN_BASE_URL.replace(/\/$/, '')}/address/${selectedWallet.address}`}
                  target="_blank"
                  rel="noreferrer"
                  className="mt-2 inline-flex items-center text-xs text-primary hover:underline"
                >
                  <ExternalLink className="h-3.5 w-3.5 mr-1" /> View wallet on Etherscan
                </a>
              )}
            </div>
            <label className="block text-sm">
              <span className="text-muted-foreground">Transaction hash (optional but recommended)</span>
              <input
                value={txHash}
                onChange={(e) => setTxHash(e.target.value.trim())}
                placeholder="0x..."
                spellCheck={false}
                autoComplete="off"
                className="mt-1 w-full rounded-xl border border-input bg-background px-3 py-2.5 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-ring"
              />
              {txHash && !normalizedTxHash && (
                <span className="mt-1 block text-xs text-warning-foreground">
                  That doesn't look like a valid EVM hash (0x + 64 hex characters) — you can still continue.
                </span>
              )}
            </label>
            <Button onClick={submitDonation} disabled={trackDonation.isPending} className="w-full h-11 rounded-xl bg-gradient-primary">
              {trackDonation.isPending ? <><Loader2 className="h-4 w-4 mr-2 animate-spin" />Processing…</> : 'I have sent the donation'}
            </Button>
          </div>
        )}

        {!isLoading && step === 'status' && (
          <div className="space-y-4 text-center animate-fade-in-up">
            <div className="mx-auto h-14 w-14 rounded-full bg-success/20 flex items-center justify-center">
              <Check className="h-7 w-7 text-success" />
            </div>
            <h3 className="text-xl font-semibold">Thank you for supporting DanStore!</h3>
            <p className="text-sm text-muted-foreground">Your contribution helps keep this project reliable and fast.</p>

            {trackError && (
              <div className="rounded-lg border border-warning/40 bg-warning/10 p-2 text-left text-xs flex items-start gap-2" role="status">
                <AlertCircle className="h-4 w-4 mt-0.5 shrink-0" />
                <span>{trackError}</span>
              </div>
            )}

            {txHash && (
              <div className="rounded-xl border border-border p-3 text-left">
                <p className="text-xs text-muted-foreground">Transaction hash</p>
                <code className="text-xs break-all">{txHash}</code>
                {txHashUrl && (
                  <a href={txHashUrl} target="_blank" rel="noreferrer" className="mt-2 inline-flex items-center text-xs text-primary hover:underline">
                    <ExternalLink className="h-3.5 w-3.5 mr-1" /> View on Etherscan
                  </a>
                )}
                {isEvmNetwork && ETHERSCAN_API_KEY && (
                  <div className="mt-2">
                    <Button
                      onClick={() => verifyTransaction()}
                      variant="outline"
                      className="h-9 text-xs"
                      disabled={!normalizedTxHash || verifyState === 'pending'}
                    >
                      {verifyState === 'pending' ? <Loader2 className="h-3.5 w-3.5 mr-1 animate-spin" /> : null}
                      Verify on-chain status
                    </Button>
                    {!normalizedTxHash && (
                      <p className="mt-2 text-xs text-warning-foreground">Enter a valid EVM tx hash (0x + 64 hex characters) to verify status.</p>
                    )}
                    {verifyMessage && (
                      <p
                        aria-live="polite"
                        className={`mt-2 text-xs ${verifyState === 'confirmed' ? 'text-success' : verifyState === 'failed' ? 'text-warning-foreground' : 'text-muted-foreground'}`}
                      >
                        {verifyMessage}
                      </p>
                    )}
                  </div>
                )}
              </div>
            )}

            {isError && (
              <div className="rounded-lg border border-warning/40 bg-warning/10 p-2 text-left text-xs flex items-start gap-2">
                <AlertCircle className="h-4 w-4 mt-0.5 shrink-0" />
                <div>
                  Could not refresh donation configuration.
                  <button onClick={() => refetch()} className="ml-1 underline">Retry</button>
                </div>
              </div>
            )}

            <Button onClick={closeDonation} className="w-full h-11 rounded-xl bg-gradient-primary">
              Done
            </Button>
          </div>
        )}
      </div>
    </div>
  );
};
