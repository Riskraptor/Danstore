import { useCallback, useEffect, useId, useRef, useState, type FocusEvent, type KeyboardEvent, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { MoreHorizontal } from 'lucide-react';
import { Button } from './ui/button';

export interface MoreOption {
  label: string;
  icon?: ReactNode;
  /** A link... */
  href?: string;
  /** ...opening in a new tab (the label says so to screen readers)... */
  external?: boolean;
  /** ...or an action. */
  onSelect?: () => void;
}

// The menu keeps the theme's own colours even inside a tinted hero:
// popover, secondary and divider aren't among the colours the tint replaces.
// The item with keyboard focus also gets the theme's focus ring, so it is
// clear which one Enter will choose.
const ITEM =
  'flex w-full items-center gap-2.5 rounded-sm px-3 py-2 text-left text-sm outline-none hover:bg-secondary focus:bg-secondary focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring [&_svg]:h-4 [&_svg]:w-4 [&_svg]:shrink-0 [&_svg]:opacity-70';

/**
 * The "…" button and its menu, as the Microsoft Store has beside Get. A menu
 * button in the WAI-ARIA pattern: Enter, Space or the arrow keys open it;
 * the arrow keys, Home and End move between items; choosing an item or
 * Escape closes it and puts focus back on the button (Escape goes no
 * further, so nothing around the menu closes with it); Tab, a click
 * elsewhere, or focus moving anywhere else closes it.
 */
export const MoreOptionsMenu = ({ items, label = 'More options' }: { items: MoreOption[]; label?: string }) => {
  const [open, setOpen] = useState(false);
  const menuId = useId();
  const wrapper = useRef<HTMLDivElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  // Which item to focus once the menu is on screen: first or last.
  const focusOnOpen = useRef<'first' | 'last'>('first');

  const itemsInMenu = () => Array.from(menu.current?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? []);

  const close = useCallback((returnFocus: boolean) => {
    setOpen(false);
    if (returnFocus) trigger.current?.focus();
  }, []);

  const openAt = (where: 'first' | 'last') => {
    focusOnOpen.current = where;
    setOpen(true);
  };

  useEffect(() => {
    if (!open) return;
    const all = itemsInMenu();
    (focusOnOpen.current === 'last' ? all[all.length - 1] : all[0])?.focus();
    const onPointerDown = (e: PointerEvent) => {
      if (!wrapper.current?.contains(e.target as Node)) close(false);
    };
    document.addEventListener('pointerdown', onPointerDown);
    return () => document.removeEventListener('pointerdown', onPointerDown);
  }, [open, close]);

  const onTriggerKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      openAt(e.key === 'ArrowDown' ? 'first' : 'last');
    }
  };

  const onMenuKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const all = itemsInMenu();
    const at = all.indexOf(document.activeElement as HTMLElement);
    const move = (i: number) => all[(i + all.length) % all.length]?.focus();
    switch (e.key) {
      case 'ArrowDown':
        move(at + 1);
        break;
      case 'ArrowUp':
        move(at - 1);
        break;
      case 'Home':
        move(0);
        break;
      case 'End':
        move(all.length - 1);
        break;
      case 'Escape':
        // The menu's Escape: not also a dialog's or a viewer's around it.
        e.stopPropagation();
        close(true);
        break;
      case ' ':
        // Links act on Enter by themselves; in a menu Space opens them too.
        // (Buttons act on Space by themselves.)
        if (!(document.activeElement instanceof HTMLAnchorElement)) return;
        document.activeElement.click();
        break;
      case 'Tab':
        // Leave the menu from its button, so Tab carries on from there.
        close(true);
        return;
      default:
        return;
    }
    e.preventDefault();
  };

  // Focus gone to something outside both the menu and its button (not just
  // away from the window): the menu closes, and focus stays where it went.
  const onBlur = (e: FocusEvent<HTMLDivElement>) => {
    if (open && e.relatedTarget instanceof Node && !wrapper.current?.contains(e.relatedTarget)) close(false);
  };

  return (
    <div ref={wrapper} className="relative" onBlur={onBlur}>
      <Button
        ref={trigger}
        type="button"
        variant="outline"
        size="icon-lg"
        aria-label={label}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        onClick={() => (open ? close(false) : openAt('first'))}
        onKeyDown={onTriggerKeyDown}
      >
        <MoreHorizontal aria-hidden="true" />
      </Button>
      {open && (
        <div
          ref={menu}
          id={menuId}
          role="menu"
          aria-label={label}
          onKeyDown={onMenuKeyDown}
          className="animate-pop absolute right-0 top-full z-50 mt-1 min-w-[13rem] rounded-md border border-[hsl(var(--divider))] bg-popover p-1 text-popover-foreground shadow-flyout"
        >
          {items.map((item) =>
            item.href && item.external ? (
              <a key={item.label} role="menuitem" tabIndex={-1} href={item.href} target="_blank" rel="noopener noreferrer" onClick={() => close(true)} className={ITEM}>
                {item.icon}
                <span>{item.label}</span>
                <span className="sr-only"> (opens in a new tab)</span>
              </a>
            ) : item.href ? (
              <Link key={item.label} role="menuitem" tabIndex={-1} to={item.href} onClick={() => close(true)} className={ITEM}>
                {item.icon}
                <span>{item.label}</span>
              </Link>
            ) : (
              <button
                key={item.label}
                type="button"
                role="menuitem"
                tabIndex={-1}
                onClick={() => {
                  close(true);
                  item.onSelect?.();
                }}
                className={ITEM}
              >
                {item.icon}
                <span>{item.label}</span>
              </button>
            ),
          )}
        </div>
      )}
    </div>
  );
};
