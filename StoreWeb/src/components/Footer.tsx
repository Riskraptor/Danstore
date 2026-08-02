import { Heart, Zap } from 'lucide-react';
import { useDonation } from '@/contexts/DonationContext';

const Footer = () => {
  const { openDonation } = useDonation();

  return (
    <footer className="border-t border-border bg-card/50 py-4 mt-auto">
      <div className="container">
        <div className="flex flex-col sm:flex-row items-center justify-center gap-3 text-xs text-muted-foreground text-center">
          <div className="flex flex-wrap items-center justify-center gap-1">
            <Zap className="h-3 w-3 text-accent" />
            <span className="font-semibold text-primary">Developed by Daniel Mwendwa</span>
            <span className="text-border">•</span>
            <span>WhatsApp: +254715417220</span>
          </div>

          <button
            onClick={() => openDonation('footer')}
            className="flex items-center gap-1.5 px-4 py-2 rounded-full border border-destructive/30 bg-destructive/10 hover:bg-destructive/15 hover:border-destructive/60 transition-all duration-200 text-destructive font-medium touch-target no-tap-zoom group shadow-sm hover:shadow-md focus:outline-none focus:ring-2 focus:ring-ring focus:ring-offset-2 focus:ring-offset-background"
            title="Support DanStore"
          >
            <Heart className="h-3.5 w-3.5 group-hover:scale-110 transition-transform" />
            <span>Support This Project</span>
          </button>
        </div>
      </div>
    </footer>
  );
};

export default Footer;
