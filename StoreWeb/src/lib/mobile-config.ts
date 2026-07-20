/**
 * Mobile Configuration and Utilities
 * Centralized mobile UX settings and helpers
 */

// Mobile breakpoints
export const BREAKPOINTS = {
  SM: 640,
  MD: 768,
  LG: 1024,
  XL: 1280,
  XXL: 1536,
} as const;

// Mobile touch targets (minimum recommended sizes)
export const TOUCH_TARGETS = {
  SMALL: { minWidth: 44, minHeight: 44 },
  LARGE: { minWidth: 48, minHeight: 48 },
  XL: { minWidth: 56, minHeight: 56 },
} as const;

// Mobile spacing configurations
export const MOBILE_SPACING = {
  containerPadding: 'px-3',
  cardPadding: 'p-4',
  buttonPadding: 'px-4 py-3',
  inputHeight: 'h-10',
  gap: {
    small: 'gap-2',
    medium: 'gap-3',
    large: 'gap-4',
  },
} as const;

// Mobile form configurations
export const MOBILE_FORM = {
  inputSize: 'text-base',
  labelSize: 'text-sm',
  helperTextSize: 'text-xs',
  spacing: 'space-y-4',
} as const;

// Mobile typography
export const MOBILE_TYPOGRAPHY = {
  heading: {
    sm: 'text-lg font-semibold',
    md: 'text-xl font-semibold',
    lg: 'text-2xl font-bold',
  },
  body: {
    sm: 'text-sm',
    md: 'text-base',
    lg: 'text-lg',
  },
  caption: {
    sm: 'text-xs',
    md: 'text-sm',
  },
} as const;

/**
 * Get responsive class names based on screen size
 */
export function getResponsiveClasses(
  mobile: string,
  tablet?: string,
  desktop?: string,
  largeDesktop?: string
): string {
  const classes = [mobile];
  
  if (tablet) classes.push(`sm:${tablet}`);
  if (desktop) classes.push(`md:${desktop}`);
  if (largeDesktop) classes.push(`lg:${largeDesktop}`);
  
  return classes.join(' ');
}

/**
 * Check if current screen is mobile
 */
export function isMobileScreen(): boolean {
  if (typeof window === 'undefined') return false;
  return window.innerWidth < BREAKPOINTS.MD;
}

/**
 * Check if current screen is tablet
 */
export function isTabletScreen(): boolean {
  if (typeof window === 'undefined') return false;
  return window.innerWidth >= BREAKPOINTS.MD && window.innerWidth < BREAKPOINTS.LG;
}

/**
 * Check if current screen is desktop
 */
export function isDesktopScreen(): boolean {
  if (typeof window === 'undefined') return false;
  return window.innerWidth >= BREAKPOINTS.LG;
}

/**
 * Mobile-safe event handlers that prevent double-tap zoom
 */
export function preventDoubleTapZoom(e: React.TouchEvent): void {
  // Prevent default touch behavior that might cause zoom
  if (e.touches.length > 1) {
    e.preventDefault();
  }
}

/**
 * Mobile-friendly class names for touchable elements
 */
export const touchableClasses = {
  base: 'touch-target no-tap-zoom',
  button: 'touch-target no-tap-zoom active:scale-[0.98]',
  input: 'mobile-input',
  card: 'mobile-card touchable',
  navItem: 'touch-target no-tap-zoom active:bg-muted/50',
} as const;

/**
 * Mobile scroll configurations
 */
export const mobileScrollClasses = {
  container: 'mobile-scroll overflow-y-auto',
  horizontal: 'mobile-scroll overflow-x-auto',
  both: 'mobile-scroll overflow-auto',
  none: 'overflow-hidden',
} as const;