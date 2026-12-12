// Who may reach the report endpoints without a browser Origin/Referer.
//
// The Windows app is not a browser, so it sends no Origin. It identifies
// itself with a "DanStore/<version>" user agent instead. This is not a
// secret: it only lets the app reach these two endpoints, which have their
// own rate limits and checks on the backend. Everything else still needs a
// same-site browser request.

const APP_USER_AGENT_PREFIX = 'DanStore/';

// path -> the one method allowed on it
const ALLOWED = {
    '/api/feedback': 'POST',
    '/api/feedback/status': 'GET',
};

/**
 * @param {string} method
 * @param {string} path  Request path (a query string is ignored).
 * @param {string} userAgent
 * @returns {boolean}
 */
export function allowsWithoutOrigin(method, path, userAgent) {
    if (typeof method !== 'string' || typeof path !== 'string' || typeof userAgent !== 'string') {
        return false;
    }
    if (!userAgent.startsWith(APP_USER_AGENT_PREFIX)) return false;

    const bare = path.split('?')[0];
    // Protection is the exact lookup below: only these two literal paths match,
    // so anything with dot segments, backslashes, encoded characters or a
    // trailing slash is refused because it is not in the list.

    const expected = ALLOWED[bare];
    return expected !== undefined && expected === method.toUpperCase();
}
