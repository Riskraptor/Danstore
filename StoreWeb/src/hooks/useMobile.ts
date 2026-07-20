import { useState, useEffect } from 'react';
import { BREAKPOINTS, isMobileScreen, isTabletScreen, isDesktopScreen } from '@/lib/mobile-config';

/**
 * Enhanced mobile detection hook with screen size information
 */
export function useMobile() {
  const [screenSize, setScreenSize] = useState({
    width: typeof window !== 'undefined' ? window.innerWidth : 0,
    height: typeof window !== 'undefined' ? window.innerHeight : 0,
  });

  const [orientation, setOrientation] = useState<'portrait' | 'landscape' | null>(null);

  useEffect(() => {
    if (typeof window === 'undefined') return;

    const handleResize = () => {
      setScreenSize({
        width: window.innerWidth,
        height: window.innerHeight,
      });

      // Update orientation
      if (window.matchMedia('(orientation: portrait)').matches) {
        setOrientation('portrait');
      } else if (window.matchMedia('(orientation: landscape)').matches) {
        setOrientation('landscape');
      }
    };

    const handleOrientationChange = () => {
      if (window.matchMedia('(orientation: portrait)').matches) {
        setOrientation('portrait');
      } else {
        setOrientation('landscape');
      }
    };

    // Initial setup
    handleResize();
    handleOrientationChange();

    // Add event listeners
    window.addEventListener('resize', handleResize);
    window.addEventListener('orientationchange', handleOrientationChange);

    return () => {
      window.removeEventListener('resize', handleResize);
      window.removeEventListener('orientationchange', handleOrientationChange);
    };
  }, []);

  // Determine screen type based on breakpoints
  const isMobile = screenSize.width < BREAKPOINTS.MD;
  const isTablet = screenSize.width >= BREAKPOINTS.MD && screenSize.width < BREAKPOINTS.LG;
  const isDesktop = screenSize.width >= BREAKPOINTS.LG;
  const isLargeDesktop = screenSize.width >= BREAKPOINTS.XL;

  // Portrait/landscape detection
  const isPortrait = orientation === 'portrait';
  const isLandscape = orientation === 'landscape';

  // Small screen checks (mobile + tablet)
  const isSmallScreen = isMobile || isTablet;

  return {
    // Screen size information
    width: screenSize.width,
    height: screenSize.height,
    
    // Device type checks
    isMobile,
    isTablet,
    isDesktop,
    isLargeDesktop,
    
    // Orientation
    isPortrait,
    isLandscape,
    orientation,
    
    // Combined checks
    isSmallScreen,
    isTouchDevice: 'ontouchstart' in window || navigator.maxTouchPoints > 0,
    
    // Breakpoint values for reference
    breakpoints: BREAKPOINTS,
  };
}

/**
 * Simple hook that returns true if screen is mobile (below MD breakpoint)
 * This is the same as the existing useIsMobile but with consistent naming
 */
export function useIsMobile() {
  const { isMobile } = useMobile();
  return isMobile;
}

/**
 * Hook that returns true if screen is tablet
 */
export function useIsTablet() {
  const { isTablet } = useMobile();
  return isTablet;
}

/**
 * Hook that returns true if screen is desktop or larger
 */
export function useIsDesktop() {
  const { isDesktop, isLargeDesktop } = useMobile();
  return isDesktop || isLargeDesktop;
}

/**
 * Hook that returns the current screen orientation
 */
export function useOrientation() {
  const { orientation, isPortrait, isLandscape } = useMobile();
  return { orientation, isPortrait, isLandscape };
}