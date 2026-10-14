import { useState } from 'react';
import { Package } from 'lucide-react';
import { cn } from '@/lib/utils';
import { sizedImageUrl } from '@/lib/safeUrl';

interface AppIconProps {
  src?: string | null;
  /** Rendered size in CSS pixels; the image is requested at twice this for sharp displays. */
  size: number;
  className?: string;
}

/** An app's logo, or a neutral placeholder when there is none or it fails to load. */
export const AppIcon = ({ src, size, className }: AppIconProps) => {
  const [failed, setFailed] = useState(false);
  const url = sizedImageUrl(src, size * 2);
  return (
    <div
      className={cn('flex shrink-0 items-center justify-center overflow-hidden rounded-xl bg-muted/60', className)}
      style={{ width: size, height: size }}
    >
      {url && !failed ? (
        <img
          src={url}
          alt=""
          width={size}
          height={size}
          loading="lazy"
          decoding="async"
          onError={() => setFailed(true)}
          className="h-full w-full object-contain p-[8%]"
        />
      ) : (
        <Package className="h-1/2 w-1/2 text-muted-foreground/40" aria-hidden="true" />
      )}
    </div>
  );
};

export default AppIcon;
