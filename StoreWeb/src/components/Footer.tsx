import { Github, Heart, ExternalLink, Zap } from 'lucide-react';

const Footer = () => {
  return (
    <footer className="border-t border-border bg-card/50 py-4 mt-auto">
      <div className="container">
        <div className="flex flex-col sm:flex-row items-center justify-center gap-3 text-xs text-muted-foreground">
          <div className="flex items-center gap-2">
            <Zap className="h-3 w-3 text-accent" />
            <span className="font-semibold text-primary">Developed by Daniel Mwendwa</span>
            <span className="text-border">•</span>
            <span>WhatsApp: +254715417220</span>
          </div>
        </div>
      </div>
    </footer>
  );
};

export default Footer;
