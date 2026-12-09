// Build-time helper for scripts/prerender.mjs (plain JavaScript, so Node can
// import it as it is).

const STYLESHEET_LINK = /<link rel="stylesheet"(?: crossorigin)? href="(\/assets\/[^"]+\.css)">/g;

/**
 * Replaces each of Vite's stylesheet links in a page with a <style> element
 * holding the file, so the first paint doesn't wait for a second request.
 * vercel.json's CSP allows inline styles (style-src 'unsafe-inline'); it
 * allows no inline scripts, and none are added. `readCss(href)` returns a
 * stylesheet's text. A page with no links (already inlined) comes back as
 * it is.
 *
 * @param {string} html
 * @param {(href: string) => string} readCss
 * @returns {string}
 */
export const inlineStylesheets = (html, readCss) =>
  html.replace(STYLESHEET_LINK, (_tag, href) => {
    const css = readCss(href);
    // Would end the <style> element early.
    if (/<\/style/i.test(css)) throw new Error(`${href} cannot be inlined: it contains "</style"`);
    return `<style>${css}</style>`;
  });
