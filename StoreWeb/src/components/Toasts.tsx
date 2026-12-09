import { useEffect } from 'react';
import { Toaster, toast } from 'sonner';
import { useTheme } from '@/contexts/ThemeContext';
import { onNotice, takeNotices } from '@/lib/notify';

/**
 * The toaster, in the page's own theme and type. App loads it on the first
 * notice (src/lib/notify.ts). This effect runs after the Toaster's own
 * (children's effects run first), so it is listening when the queue drains.
 */
const Toasts = () => {
  const { resolvedTheme } = useTheme();

  useEffect(
    () =>
      onNotice(() => {
        for (const notice of takeNotices()) {
          if (notice.kind === 'success') toast.success(notice.title);
          else if (notice.kind === 'error') toast.error(notice.title);
          else toast(notice.title, { description: notice.description });
        }
      }),
    []
  );

  return <Toaster theme={resolvedTheme} toastOptions={{ className: 'font-sans' }} />;
};

export default Toasts;
