import { useState } from 'react';
import { Package } from 'lucide-react';
import { cn } from '@/lib/utils';
import { safeImageUrl } from '@/lib/safeUrl';
import { StoreImage } from './StoreImage';

interface AppIconProps {
  src?: string | null;
  /** Rendered size in CSS pixels; the image is requested at twice this for sharp displays. */
  size: number;
  className?: string;
}

/** An app's logo, or a neutral placeholder when there is none or it fails to load. */
export const AppIcon = ({ src, size, className }: AppIconProps) => {
  // Remembered by source, so a reused icon slot retries a new app's logo.
  const [failedSrc, setFailedSrc] = useState<string | null>(null);
  const [loadedSrc, setLoadedSrc] = useState<string | null>(null);
  const showImage = !!src && !!safeImageUrl(src) && failedSrc !== src;
  const loading = showImage && loadedSrc !== src;
  return (
    <div
      className={cn(
        'flex shrink-0 items-center justify-center overflow-hidden rounded-xl',
        // In dark mode every icon sits on the same soft light tile, so logos
        // drawn on white (ChatGPT, many others) don't glow as bright squares.
        loading ? 'shimmer' : showImage ? 'bg-muted/60 dark:bg-[hsl(220_12%_88%)]' : 'bg-muted/60',
        className,
      )}
      style={{ width: size, height: size }}
    >
      {showImage ? (
        <StoreImage
          key={src}
          src={src}
          requestWidth={size * 2}
          onUnavailable={() => setFailedSrc(src)}
          onLoaded={() => setLoadedSrc(src)}
          width={size}
          height={size}
          loading="lazy"
          decoding="async"
          className="h-full w-full object-contain p-[8%] dark:brightness-95"
        />
      ) : (
        <Package className="h-1/2 w-1/2 text-muted-foreground/40" aria-hidden="true" />
      )}
    </div>
  );
};

export default AppIcon;
