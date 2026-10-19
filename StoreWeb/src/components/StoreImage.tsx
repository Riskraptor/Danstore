import { useCallback, useState, type ImgHTMLAttributes } from 'react';
import { cn } from '@/lib/utils';
import { safeImageUrl, sizedImageUrl } from '@/lib/safeUrl';

interface StoreImageProps extends Omit<ImgHTMLAttributes<HTMLImageElement>, 'src' | 'onError' | 'onLoad'> {
  src?: string | null;
  /** Width to ask Microsoft's image service for. */
  requestWidth: number;
  /** Called when neither the sized nor the original image loads (or is too small). */
  onUnavailable?: () => void;
  /** Called once the image has loaded and is shown. */
  onLoaded?: () => void;
  /** Leave the image out when it is narrower than this (tiny art stretched into a banner). */
  minNaturalWidth?: number;
}

/**
 * A Store image at about `requestWidth` pixels. Microsoft's image service
 * refuses (HTTP 400) widths far beyond the original's, and some apps' art
 * is tiny (a 50px "hero"), so a refused size falls back to the original;
 * if that fails too the image is left out. Give it a `key` of the source
 * when the source can change.
 *
 * The image fades in once it has loaded instead of painting in line by line;
 * callers show a placeholder behind it until `onLoaded`.
 */
export const StoreImage = ({ src, requestWidth, onUnavailable, onLoaded, minNaturalWidth = 0, alt = '', className, ...props }: StoreImageProps) => {
  const [stage, setStage] = useState<'sized' | 'original' | 'gone'>('sized');
  const [loaded, setLoaded] = useState(false);
  const sized = sizedImageUrl(src, requestWidth);
  const original = safeImageUrl(src);
  const url = stage === 'sized' ? sized : stage === 'original' ? original : undefined;

  const giveUp = () => {
    setStage('gone');
    onUnavailable?.();
  };
  const accept = (img: HTMLImageElement) => {
    if (img.naturalWidth < minNaturalWidth) return giveUp();
    setLoaded(true);
    onLoaded?.();
  };
  // A cached image can finish loading before React attaches onLoad.
  const ref = useCallback(
    (img: HTMLImageElement | null) => {
      if (img?.complete && img.naturalWidth > 0) accept(img);
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [url],
  );

  if (!url) return null;
  return (
    <img
      {...props}
      ref={ref}
      alt={alt}
      src={url}
      className={cn('transition-opacity duration-300', loaded ? 'opacity-100' : 'opacity-0', className)}
      onLoad={(e) => accept(e.currentTarget)}
      onError={() => (stage === 'sized' && original && original !== sized ? setStage('original') : giveUp())}
    />
  );
};
