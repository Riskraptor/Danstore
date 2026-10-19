// The parts of the Sentry SDK DanStore uses. sentry.ts imports this module
// on demand; naming the exports (rather than importing the whole package)
// lets the bundler leave out session replay, feedback and tracing.
export { captureException, init } from '@sentry/react';
