import { AlertCircle, ArrowLeft, Check, Copy, ExternalLink, Heart, Loader2, Wallet } from 'lucide-react';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useDonationConfig, useTrackDonation } from '@/hooks/useStoreApi';
import { useDonation } from '@/contexts/DonationContext';
import { Button } from './ui/button';

type DonationStep = 'amount' | 'wallet' | 'confirm' | 'status';

const FALLBACK_WALLET = import.meta.env.VITE_DONATION_WALLET_ADDRESS || '';
const ETHERSCAN_BASE_URL = import.meta.env.VITE_ETHERSCAN_BASE_URL || 'https://etherscan.io';
const ETHERSCAN_API_URL = import.meta.env.VITE_ETHERSCAN_API_URL || 'https://api.etherscan.io/api';
const ETHERSCAN_API_KEY = import.meta.env.VITE_ETHERSCAN_API_KEY || '';
const PRESET_AMOUNTS = [5, 15, 30, 75];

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
  const { data, isLoading, isError, refetch } = useDonationConfig();
  const trackDonation = useTrackDonation();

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
    const interval = window.setInterval(() => {
      verifyTransaction(true);
    }, 15000);
    return () => window.clearInterval(interval);
  }, [isDonationOpen, step, normalizedTxHash, isEvmNetwork, verifyTransaction]);

  if (!isDonationOpen) return null;

  const resolvedAmount = customAmount.trim() ? Number(customAmount) : amountUsd;
  const validAmount = Number.isFinite(resolvedAmount) && resolvedAmount > 0;

  const submitDonation = async () => {
    setTrackError('');
    try {
      await trackDonation.mutateAsync({
        amountUsd: validAmount ? resolvedAmount : undefined,
        method: selectedWallet ? `${selectedWallet.currency}${selectedWallet.network ? `-${selectedWallet.network}` : ''}` : 'unknown',
        message: normalizedTxHash ? `tx:${normalizedTxHash}` : undefined,
      });
      setStep('status');
      if (normalizedTxHash && isEvmNetwork && ETHERSCAN_API_KEY) {
        await verifyTransaction();
      }
    } catch {
      setTrackError('Could not confirm your donation action. Please retry.');
    }
  };

  const handleCopy = async () => {
    if (!selectedWallet) return;
    await navigator.clipboard.writeText(selectedWallet.address);
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  const stepIndex = ['amount', 'wallet', 'confirm', 'status'].indexOf(step);

  return (
    <div className="fixed inset-0 z-[100] flex items-center justify-center p-3 sm:p-4">
      <div
        className="absolute inset-0 bg-black/70 backdrop-blur-sm animate-fade-in"
        onClick={closeDonation}
      />
      <div className="relative bg-card border border-border rounded-2xl shadow-2xl max-w-xl w-full p-4 sm:p-6 animate-scale-in overflow-hidden">
        <div className="absolute -top-16 -right-16 w-32 h-32 bg-primary/20 rounded-full blur-3xl pointer-events-none" />
        <div className="absolute -bottom-20 -left-20 w-40 h-40 bg-accent/20 rounded-full blur-3xl pointer-events-none" />

        <div className="relative mb-5">
          <div className="flex items-center justify-between gap-2 mb-4">
            <div className="inline-flex items-center gap-2 rounded-full border border-border bg-muted/40 px-3 py-1 text-xs text-muted-foreground">
              <Heart className="h-3.5 w-3.5 text-destructive" />
              <span>Support DanStore</span>
              <span className="text-[10px] uppercase tracking-wide text-primary">{entryPoint}</span>
            </div>
            {step !== 'amount' && step !== 'status' && (
              <Button
                onClick={() => setStep(step === 'confirm' ? 'wallet' : 'amount')}
                variant="ghost"
                className="h-8 px-2"
              >
                <ArrowLeft className="h-4 w-4 mr-1" /> Back
              </Button>
            )}
          </div>

          <h2 className="text-xl sm:text-2xl font-bold text-gradient">Fast, secure donation flow</h2>
          <p className="text-muted-foreground text-sm mt-1">
            Step {stepIndex + 1} of 4 · amount → wallet → confirm → status
          </p>
          <div className="mt-3 h-1.5 rounded-full bg-muted overflow-hidden">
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
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2">
              {PRESET_AMOUNTS.map((preset) => (
                <Button
                  key={preset}
                  type="button"
                  variant={amountUsd === preset && !customAmount ? 'default' : 'outline'}
                  className="h-11 rounded-xl"
                  onClick={() => {
                    setCustomAmount('');
                    setAmountUsd(preset);
                  }}
                >
                  ${preset}
                </Button>
              ))}
            </div>
            <label className="block text-sm">
              <span className="text-muted-foreground">Custom amount (USD)</span>
              <input
                value={customAmount}
                onChange={(e) => setCustomAmount(e.target.value)}
                placeholder="e.g. 25"
                inputMode="decimal"
                className="mt-1 w-full rounded-xl border border-input bg-background px-3 py-2.5 text-sm"
              />
            </label>
            {!validAmount && <p className="text-xs text-destructive">Enter a valid amount above $0.</p>}
            <Button
              onClick={() => setStep('wallet')}
              disabled={!validAmount || (wallets.length === 0 && !isError)}
              className="w-full h-11 rounded-xl bg-gradient-primary hover:opacity-95"
            >
              Continue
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
                    className={`w-full rounded-xl border p-3 text-left transition-all ${active ? 'border-primary bg-primary/10' : 'border-border hover:border-primary/50'}`}
                  >
                    <div className="flex items-center justify-between gap-3">
                      <div>
                        <p className="text-sm font-semibold">{wallet.currency}</p>
                        <p className="text-xs text-muted-foreground">{wallet.network ?? 'Native network'}</p>
                      </div>
                      <Wallet className="h-4 w-4 text-primary" />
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
              <p className="text-xs text-muted-foreground mb-1">Send ${resolvedAmount} using</p>
              <p className="text-sm font-semibold">{selectedWallet.currency} {selectedWallet.network ? `(${selectedWallet.network})` : ''}</p>
              <div className="mt-2 flex items-center gap-2 rounded-lg border border-border bg-background p-2">
                <code className="flex-1 text-xs break-all">{selectedWallet.address}</code>
                <Button onClick={handleCopy} size="sm" variant="ghost" className="h-8 w-8 p-0 shrink-0">
                  {copied ? <Check className="h-4 w-4 text-success" /> : <Copy className="h-4 w-4" />}
                </Button>
              </div>
              {copied && <p className="text-xs text-success mt-2">✓ Address copied</p>}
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
                className="mt-1 w-full rounded-xl border border-input bg-background px-3 py-2.5 text-sm"
              />
            </label>
            {trackError && <p className="text-xs text-destructive">{trackError}</p>}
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
                    <Button onClick={() => verifyTransaction()} variant="outline" className="h-9 text-xs">
                      {verifyState === 'pending' ? <Loader2 className="h-3.5 w-3.5 mr-1 animate-spin" /> : null}
                      Verify on-chain status
                    </Button>
                    {!normalizedTxHash && (
                      <p className="mt-2 text-xs text-warning-foreground">Enter a valid EVM tx hash (0x + 64 hex characters) to verify status.</p>
                    )}
                    {verifyMessage && (
                      <p className={`mt-2 text-xs ${verifyState === 'confirmed' ? 'text-success' : verifyState === 'failed' ? 'text-warning-foreground' : 'text-muted-foreground'}`}>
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
