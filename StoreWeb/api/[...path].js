// Catch-all Vercel entry point for /api/*: delegates to the shared proxy
// implementation in api/_proxy.js. Vercel matches it for one segment after
// /api/ only (/api/donate, /api/feedback); the nested addresses the site and
// the app call (/api/donate/supporters, /api/feedback/status) are sent to
// api/index.js by a rewrite in vercel.json, so a new nested one needs adding
// there. Either way the request URL (req.url) is the address asked for and is
// forwarded verbatim, so no path reconstruction from req.query is needed here.
import handleProxy from './_proxy.js';

export default handleProxy;
