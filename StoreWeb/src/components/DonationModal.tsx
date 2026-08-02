import { Heart, Copy, Check, ExternalLink } from 'lucide-react';
import { useState } from 'react';
import { Button } from './ui/button';

interface DonationModalProps {
  isOpen: boolean;
  onClose: () => void;
}

// Wallet address from environment variable (set in Vercel dashboard)
const DONATION_WALLET = import.meta.env.VITE_DONATION_WALLET_ADDRESS || '';

export const DonationModal = ({ isOpen, onClose }: DonationModalProps) => {
  const [copied, setCopied] = useState(false);

  // Show fallback message if wallet address is not configured
  if (!DONATION_WALLET) {
    return (
      <div className="fixed inset-0 z-[100] flex items-center justify-center p-4">
        <div 
          className="absolute inset-0 bg-black/60 backdrop-blur-sm animate-fade-in"
          onClick={onClose}
        />
        <div className="relative bg-card border border-border rounded-2xl shadow-2xl max-w-md w-full p-6 animate-scale-in">
          <div className="text-center space-y-4">
            <Heart className="h-12 w-12 text-muted-foreground mx-auto" />
            <h2 className="text-xl font-bold">Donation Not Configured</h2>
            <p className="text-muted-foreground text-sm">
              Please set the VITE_DONATION_WALLET_ADDRESS environment variable in Vercel.
            </p>
            <Button onClick={onClose} className="bg-gradient-primary">
              Close
            </Button>
          </div>
        </div>
      </div>
    );
  }

  if (!isOpen) return null;

  const handleCopy = async () => {
    await navigator.clipboard.writeText(DONATION_WALLET);
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  const handleEtherscan = () => {
    window.open(`https://etherscan.io/address/${DONATION_WALLET}`, '_blank');
  };

  return (
    <div className="fixed inset-0 z-[100] flex items-center justify-center p-4">
      {/* Backdrop with blur */}
      <div 
        className="absolute inset-0 bg-black/60 backdrop-blur-sm animate-fade-in"
        onClick={onClose}
      />
      
      {/* Modal Content */}
      <div className="relative bg-card border border-border rounded-2xl shadow-2xl max-w-md w-full p-6 animate-scale-in overflow-hidden">
        {/* Glow Effect */}
        <div className="absolute -top-20 -right-20 w-40 h-40 bg-primary/20 rounded-full blur-3xl pointer-events-none" />
        <div className="absolute -bottom-20 -left-20 w-40 h-40 bg-accent/20 rounded-full blur-3xl pointer-events-none" />
        
        {/* Header */}
        <div className="relative text-center space-y-2 mb-6">
          <div className="inline-flex items-center justify-center w-16 h-16 rounded-full bg-gradient-primary mb-2 animate-pulse-soft">
            <Heart className="h-8 w-8 text-white fill-white" />
          </div>
          <h2 className="text-2xl font-bold text-gradient">Support DanStore</h2>
          <p className="text-muted-foreground text-sm">
            Your donations help keep this service running and improving!
          </p>
        </div>

        {/* Donation Info */}
        <div className="relative space-y-4 mb-6">
          <div className="bg-muted/50 rounded-xl p-4 border border-border">
            <div className="flex items-center gap-2 mb-2">
              <span className="text-xs font-semibold text-primary">USDT (ERC-20)</span>
              <span className="text-[10px] px-2 py-0.5 rounded-full bg-primary/10 text-primary">Ethereum Network</span>
            </div>
            <p className="text-[11px] text-muted-foreground mb-2">
              Send USDT tokens on Ethereum network to the address below:
            </p>
            
            {/* Wallet Address */}
            <div className="flex items-center gap-2 bg-background rounded-lg p-3 border border-border">
              <code className="flex-1 text-xs break-all font-mono text-foreground">
                {DONATION_WALLET}
              </code>
              <Button
                onClick={handleCopy}
                size="sm"
                variant="ghost"
                className="h-8 w-8 p-0 shrink-0"
              >
                {copied ? (
                  <Check className="h-4 w-4 text-success" />
                ) : (
                  <Copy className="h-4 w-4" />
                )}
              </Button>
            </div>
            
            {copied && (
              <p className="text-xs text-success mt-2 animate-fade-in">
                ✓ Address copied to clipboard!
              </p>
            )}
          </div>

          {/* Warning */}
          <div className="bg-warning/10 border border-warning/30 rounded-lg p-3">
            <p className="text-[11px] text-warning-foreground">
              ⚠️ <strong>Important:</strong> Only send USDT (ERC-20) tokens to this address. 
              Sending other tokens or on different networks may result in permanent loss.
            </p>
          </div>
        </div>

        {/* Actions */}
        <div className="relative flex gap-2">
          <Button
            onClick={handleEtherscan}
            variant="outline"
            className="flex-1 h-10 text-sm"
          >
            <ExternalLink className="h-4 w-4 mr-2" />
            View on Etherscan
          </Button>
          <Button
            onClick={onClose}
            className="flex-1 h-10 text-sm bg-gradient-primary hover:opacity-90"
          >
            Close
          </Button>
        </div>
      </div>
    </div>
  );
};
