import { Github, Heart, ExternalLink, Zap } from 'lucide-react';
import { useState } from 'react';
import { DonationModal } from './DonationModal';

const Footer = () => {
  const [showDonationModal, setShowDonationModal] = useState(false);

  return (
    <>
      <footer className="border-t border-border bg-card/50 py-4 mt-auto">
        <div className="container">
          <div className="flex flex-col sm:flex-row items-center justify-center gap-3 text-xs text-muted-foreground text-center">
            <div className="flex flex-wrap items-center justify-center gap-1">
              <Zap className="h-3 w-3 text-accent" />
              <span className="font-semibold text-primary">Developed by Daniel Mwendwa</span>
              <span className="text-border">•</span>
              <span>WhatsApp: +254715417220</span>
            </div>
            
            {/* Donate Button in Footer */}
            <button
              onClick={() => setShowDonationModal(true)}
              className="flex items-center gap-1.5 px-3 py-1.5 rounded-full bg-gradient-primary/10 hover:bg-gradient-primary/20 transition-all text-destructive font-medium touch-target no-tap-zoom group"
              title="Support DanStore"
            >
              <Heart className="h-3.5 w-3.5 group-hover:scale-110 transition-transform" />
              <span>Support This Project</span>
            </button>
          </div>
        </div>
      </footer>

      {/* Donation Modal */}
      <DonationModal 
        isOpen={showDonationModal} 
        onClose={() => setShowDonationModal(false)} 
      />
    </>
  );
};

export default Footer;
