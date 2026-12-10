import type { Config } from "tailwindcss";

export default {
  darkMode: ["class"],
  content: ["./pages/**/*.{ts,tsx}", "./components/**/*.{ts,tsx}", "./app/**/*.{ts,tsx}", "./src/**/*.{ts,tsx}", "./api/_appPage.js", "./download.html"],
  prefix: "",
  theme: {
    container: {
      center: true,
      padding: { DEFAULT: "1rem", sm: "1.5rem", lg: "2rem" },
      screens: {
        "2xl": "1280px",
      },
    },
    extend: {
      // Windows 11's type, from the system: nothing to download, so text
      // never waits or reflows. Segoe UI Variable (Windows 11) in its Text cut
      // for reading and its Display cut for page titles, then the static
      // Segoe UI (Windows 10), then each other system's own UI font.
      fontFamily: {
        sans: ['"Segoe UI Variable Text"', '"Segoe UI"', 'system-ui', '-apple-system', 'BlinkMacSystemFont', 'Roboto', '"Helvetica Neue"', 'Arial', 'sans-serif'],
        display: ['"Segoe UI Variable Display"', '"Segoe UI"', 'system-ui', '-apple-system', 'BlinkMacSystemFont', 'Roboto', '"Helvetica Neue"', 'Arial', 'sans-serif'],
        mono: ['"Cascadia Mono"', '"Cascadia Code"', 'Consolas', 'ui-monospace', 'SFMono-Regular', 'Menlo', '"Liberation Mono"', 'monospace'],
      },
      // Fluent's type ramp (size / line height): title 28/36, subtitle 20/28,
      // body 14/20, caption 12/16.
      fontSize: {
        title: ['1.75rem', '2.25rem'],
        subtitle: ['1.25rem', '1.75rem'],
        body: ['0.875rem', '1.25rem'],
        caption: ['0.75rem', '1rem'],
      },
      colors: {
        border: "hsl(var(--border))",
        input: "hsl(var(--input))",
        ring: "hsl(var(--ring))",
        background: "hsl(var(--background))",
        foreground: "hsl(var(--foreground))",
        // The header bar and other surfaces between the window and a card.
        layer: "hsl(var(--layer))",
        // Lines between rows inside a card or bar.
        divider: "hsl(var(--divider))",
        // Text boxes, selects and standard buttons (the app's ControlBrush).
        control: "hsl(var(--control))",
        primary: {
          DEFAULT: "hsl(var(--primary))",
          foreground: "hsl(var(--primary-foreground))",
          hover: "hsl(var(--primary-hover))",
          text: "hsl(var(--primary-text))",
        },
        secondary: {
          DEFAULT: "hsl(var(--secondary))",
          foreground: "hsl(var(--secondary-foreground))",
        },
        destructive: {
          DEFAULT: "hsl(var(--destructive))",
          foreground: "hsl(var(--destructive-foreground))",
        },
        success: {
          DEFAULT: "hsl(var(--success))",
          foreground: "hsl(var(--success-foreground))",
        },
        warning: {
          DEFAULT: "hsl(var(--warning))",
          foreground: "hsl(var(--warning-foreground))",
        },
        muted: {
          DEFAULT: "hsl(var(--muted))",
          foreground: "hsl(var(--muted-foreground))",
        },
        accent: {
          DEFAULT: "hsl(var(--accent))",
          foreground: "hsl(var(--accent-foreground))",
        },
        popover: {
          DEFAULT: "hsl(var(--popover))",
          foreground: "hsl(var(--popover-foreground))",
        },
        card: {
          DEFAULT: "hsl(var(--card))",
          foreground: "hsl(var(--card-foreground))",
          hover: "hsl(var(--card-hover))",
        },
      },
      // Fluent's radii: cards and flyouts 8px (lg), boxes and rows 6px (md),
      // controls and buttons 4px (sm).
      borderRadius: {
        lg: "var(--radius)",
        md: "calc(var(--radius) - 2px)",
        sm: "calc(var(--radius) - 4px)",
        xl: "0.875rem",
        "2xl": "1.125rem",
      },
      // Flat surfaces: only flyouts, menus, dialogs and popups cast a shadow.
      boxShadow: {
        flyout: "var(--shadow-flyout)",
      },
      // The app's motion: 140 ms, easing out (CubicEaseOut).
      transitionDuration: {
        DEFAULT: "140ms",
      },
      transitionTimingFunction: {
        DEFAULT: "cubic-bezier(0.33, 1, 0.68, 1)",
        fluent: "cubic-bezier(0.33, 1, 0.68, 1)",
      },
      keyframes: {
        "accordion-down": {
          from: { height: "0" },
          to: { height: "var(--radix-accordion-content-height)" },
        },
        "accordion-up": {
          from: { height: "var(--radix-accordion-content-height)" },
          to: { height: "0" },
        },
      },
      animation: {
        "accordion-down": "accordion-down 0.2s ease-out",
        "accordion-up": "accordion-up 0.2s ease-out",
      },
    },
  },
  plugins: [require("tailwindcss-animate")],
} satisfies Config;
