import { useState, type ImgHTMLAttributes } from 'react';
import { safeImageUrl, sizedImageUrl } from '@/lib/safeUrl';

interface StoreImageProps extends Omit<ImgHTMLAttributes<HTMLImageElement>, 'src' | 'onError' | 'onLoad'> {
  src?: string | null;
  /** Width to ask Microsoft's image service for. */
  requestWidth: number;
  /** Called when neither the sized nor the original image loads (or is too small). */
  onUnavailable?: () => void;
  /** Leave the image out when it is narrower than this (tiny art stretched into a banner). */
  minNaturalWidth?: number;
}

/**
 * A Store image at about `requestWidth` pixels. Microsoft's image service
 * refuses (HTTP 400) widths far beyond the original's, and some apps' art
 * is tiny (a 50px "hero"), so a refused size falls back to the original;
 * if that fails too the image is left out. Give it a `key` of the source
 * when the source can change.
 */
export const StoreImage = ({ src, requestWidth, onUnavailable, minNaturalWidth = 0, alt = '', ...props }: StoreImageProps) => {
  const [stage, setStage] = useState<'sized' | 'original' | 'gone'>('sized');
  const sized = sizedImageUrl(src, requestWidth);
  const original = safeImageUrl(src);
  const url = stage === 'sized' ? sized : stage === 'original' ? original : undefined;
  if (!url) return null;
  const giveUp = () => {
    setStage('gone');
    onUnavailable?.();
  };
  return (
    <img
      {...props}
      alt={alt}
      src={url}
      onLoad={(e) => e.currentTarget.naturalWidth < minNaturalWidth && giveUp()}
      onError={() => (stage === 'sized' && original && original !== sized ? setStage('original') : giveUp())}
    />
  );
};
