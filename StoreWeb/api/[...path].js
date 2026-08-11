// Catch-all Vercel entry point for /api/* — delegates to the shared proxy
// implementation in api/_proxy.js. Kept because Vercel's filesystem router
// otherwise misses nested paths under /api/* that don't have their own
// handler; the request URL (req.url) is forwarded verbatim, so no
// path reconstruction from req.query is needed here.
import handleProxy from './_proxy.js';

export default handleProxy;
