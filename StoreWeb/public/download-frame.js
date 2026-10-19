// Runs inside a hidden, sandboxed frame (opaque origin) on DanStore's package
// pages and opens package files in the top window when the page asks it to.
// See src/lib/downloadFrame.ts for why. Plain ES5 on purpose: it is served
// as-is, not built.
(function () {
  // The hosts Microsoft serves Store and Windows Update files from. Keep in
  // step with DOWNLOAD_HOST_SUFFIXES in src/lib/safeUrl.ts.
  var HOSTS = /(^|\.)(delivery\.mp\.microsoft\.com|windowsupdate\.com|microsoft\.com|s-microsoft\.com|msecnd\.net|akamaized\.net|akamai\.net|azureedge\.net)$/i;

  function isPackageUrl(value) {
    if (typeof value !== 'string') return false;
    try {
      var url = new URL(value);
      return (url.protocol === 'http:' || url.protocol === 'https:') && !url.username && !url.password && HOSTS.test(url.hostname);
    } catch (e) {
      return false;
    }
  }

  window.addEventListener('message', function (event) {
    // Only the page that embeds this frame (same site, per frame-ancestors).
    if (event.source !== window.parent) return;
    var data = event.data;
    if (!data || data.type !== 'danstore:download' || !isPackageUrl(data.url)) return;
    window.parent.postMessage({ type: 'danstore:download-started', url: data.url }, '*');
    window.top.location.href = data.url;
  });

  window.parent.postMessage({ type: 'danstore:download-frame-ready' }, '*');
})();
