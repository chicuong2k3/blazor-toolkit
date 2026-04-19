# PWA Service Worker — SIMD-aware caching

Use this file when the Blazor WASM app is a **PWA** (service worker + offline cache). Option 2 in [SKILL.md](SKILL.md) alone does not cover PWAs: the service worker caches by manifest at install time and must cache the correct build (SIMD or compat).

## Prerequisite

Step 4 of the publish script in [SKILL.md](SKILL.md) must copy the compat manifest alongside the default one:

```bash
# PWA only — copy compat service-worker-assets.js
if [ -f "bin/PublishCompat/wwwroot/service-worker-assets.js" ]; then
  cp "bin/PublishCompat/wwwroot/service-worker-assets.js" \
     "bin/Publish/wwwroot/service-worker-assets-compat.js"
fi
```

Windows equivalent:

```bat
copy /Y "bin\PublishCompat\wwwroot\service-worker-assets.js" ^
        "bin\Publish\wwwroot\service-worker-assets-compat.js"
```

## service-worker.published.js

Replace the default `service-worker.published.js` with:

```js
(async function () {
  // Load wasm-feature-detect inside the worker
  self.importScripts('./wasm-feature-detect.1.5.1.js');

  const supportsSimd = await wasmFeatureDetect.simd();
  const supportsExceptions = await wasmFeatureDetect.exceptions();
  const useCompatMode = !supportsSimd || !supportsExceptions;

  const serviceWorkerAssetsFile = useCompatMode
    ? './service-worker-assets-compat.js'
    : './service-worker-assets.js';
  self.importScripts(serviceWorkerAssetsFile);

  if (useCompatMode) {
    self.assetsManifest.assets.forEach((o) => {
      if (o.url.startsWith('_framework/')) {
        o.url = o.url.replace('_framework/', '_frameworkCompat/');
      }
    });
  }

  // --- Standard Blazor WASM service worker below, unchanged ---

  self.addEventListener('install', (event) => event.waitUntil(onInstall(event)));
  self.addEventListener('activate', (event) => event.waitUntil(onActivate(event)));
  self.addEventListener('fetch', (event) => event.respondWith(onFetch(event)));

  const cacheNamePrefix = 'offline-cache-';
  const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}`;
  const offlineAssetsInclude = [/\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.js$/, /\.json$/, /\.css$/, /\.woff$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.blat$/, /\.dat$/];
  const offlineAssetsExclude = [/^service-worker\.js$/];

  const base = '/'; // change if hosted on a subpath
  const baseUrl = new URL(base, self.origin);
  const manifestUrlList = self.assetsManifest.assets.map((a) => new URL(a.url, baseUrl).href);

  async function onInstall() {
    const assetsRequests = self.assetsManifest.assets
      .filter((a) => offlineAssetsInclude.some((p) => p.test(a.url)))
      .filter((a) => !offlineAssetsExclude.some((p) => p.test(a.url)))
      .map((a) => new Request(a.url, { integrity: a.hash, cache: 'no-cache' }));
    const cache = await caches.open(cacheName);
    await cache.addAll(assetsRequests);
  }

  async function onActivate() {
    const keys = await caches.keys();
    await Promise.all(
      keys.filter((k) => k.startsWith(cacheNamePrefix) && k !== cacheName).map((k) => caches.delete(k))
    );
  }

  async function onFetch(event) {
    let cachedResponse = null;
    if (event.request.method === 'GET') {
      const shouldServeIndexHtml =
        event.request.mode === 'navigate' &&
        !manifestUrlList.some((url) => url === event.request.url);
      const request = shouldServeIndexHtml ? 'index.html' : event.request;
      const cache = await caches.open(cacheName);
      cachedResponse = await cache.match(request);
    }
    return cachedResponse || fetch(event.request);
  }
})();
```

## Key points

- The `.dat` pattern in `offlineAssetsInclude` is required so `icudt.dat` is actually cached offline in compat mode.
- `wasm-feature-detect.*.js` must be served from the app origin — a CDN-hosted copy breaks offline PWAs.
- Subpath hosting: set `const base = '/your-subpath/';` and ensure `<base href="...">` in `index.html` matches.

## PWA verification

- [ ] Hard refresh + offline reload works in modern browser (SIMD build cached).
- [ ] Hard refresh + offline reload works on a compat-path device (compat build cached).
- [ ] `service-worker-assets-compat.js` is present in the published output.
- [ ] Cache version bumps when you redeploy (check `self.assetsManifest.version`).
