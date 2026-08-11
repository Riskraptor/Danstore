// Vercel entry point for /api — delegates to the shared proxy implementation.
// All real logic lives in api/_proxy.js so this and api/[...path].js can
// never drift apart.
import handleProxy from './_proxy.js';

export default handleProxy;
