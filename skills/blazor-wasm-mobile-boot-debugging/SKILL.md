---
name: blazor-wasm-mobile-boot-debugging
description: Surface Blazor WebAssembly startup failures on mobile browsers (iOS Safari, Android WebView) where users have no DevTools. Inject Eruda on demand, show a visible boot error UI instead of a blank page, wait for the Blazor global, and map common symptoms (404, 403, CSP, stale fingerprinted HTML) to root causes.
compatibility: dotnet>=8.0, eruda>=3.x, wasm-feature-detect>=1.5.1 (when also using SIMD compat)
---

# Blazor WASM Mobile Boot Debugging

## When to use this skill

Use this skill when:

- A Blazor WASM app works on desktop but shows a blank page or `ReferenceError: Can't find variable: Blazor` on iPhone Safari / Android Chrome / in-app WebViews (Facebook, Zalo, LINE).
- Users report "trắng trang" / "white screen" but you can't reproduce because you don't have their device.
- A fingerprinted asset (`blazor.webassembly#[.{fingerprint}].js`) is loading a stale HTML shell, and you need to prove it without installing remote debugging tools.
- You want a one-URL way (`?debug=1`) for non-technical testers to capture a device's console output.

Do **not** use this skill as a replacement for real remote debugging (Safari Web Inspector over USB, `chrome://inspect`). It's a fallback for when those aren't available — e.g. production users, non-developer testers, app-store WebViews.

## Root cause recap

Mobile browsers hide everything useful by default:

- **No DevTools console** → `console.error` is invisible. An exception during boot = blank page.
- **iOS Safari parses scripts on the main thread** → a slow network can leave `window.Blazor` undefined when your IIFE reaches `Blazor.start(...)`, producing `ReferenceError: Can't find variable: Blazor`.
- **Script `<script src=...>` 404/403 is silent** → no `onerror` handler means you see nothing, just a missing symbol later.
- **In-app WebViews aggressively cache HTML** → a stale shell references old fingerprinted assets that no longer exist, producing the same `Blazor` ReferenceError with no obvious cause.
- **CSP blocks inline scripts** → your detection IIFE never runs, but browsers report this only in DevTools.

Fix: make the boot path **loud by default** (visible error UI, onerror handlers, fingerprint-mismatch detection) and **inspectable on demand** (Eruda injected via `?debug=1`).

## Decision: three layers, pick what you need

| Layer | When to include |
|-------|-----------------|
| **1. Visible boot error UI** | Always. Zero-cost. Turns a blank page into a readable error message. |
| **2. Loader safety (`onerror` + `waitForBlazor`)** | Always. Catches 404/CSP and iOS Safari timing. |
| **3. Eruda on `?debug=1`** | When you need non-technical users to capture logs in production. |

All three work independently. Add them in order as problems surface.

## Layer 1 — visible boot error UI

Before the Blazor script, add a hidden error container:

```html
<div id="blazor-error-ui" style="display:none;position:fixed;bottom:0;left:0;right:0;
     background:#b91c1c;color:#fff;padding:1rem;z-index:99999;font:14px/1.5 system-ui;">
  An unhandled error has occurred.
  <a href="." class="reload" style="color:#fff;text-decoration:underline;">Reload</a>
  <a class="dismiss" style="color:#fff;cursor:pointer;margin-left:.5rem;">Dismiss</a>
</div>
```

In the bootstrap script, define a surfacing helper:

```js
function showBootError(msg) {
  console.error('[boot]', msg);
  var ui = document.getElementById('blazor-error-ui');
  if (ui) {
    ui.style.display = 'block';
    var t = document.createElement('div');
    t.textContent = msg;
    t.style.cssText = 'font:12px/1.4 monospace;margin-top:.5rem;opacity:.8;';
    ui.insertBefore(t, ui.firstChild);
  }
}

// Catch anything that escapes the boot IIFE.
window.addEventListener('error', function (e) {
  if (e && e.message && /Blazor|WebAssembly|CompileError/i.test(e.message)) {
    showBootError('Runtime error: ' + e.message);
  }
});
```

Wrap the boot IIFE body in `try/catch` and call `showBootError` from the catch block.

## Layer 2 — loader safety

### 2a. `onerror` on every `<script src=...>` that matters

```html
<script src="_framework/blazor.webassembly#[.{fingerprint}].js"
        autostart="false"
        onerror="window.__blazorLoaderFailed=true;console.error('[boot] Blazor loader script failed to load');"></script>
<script src="wasm-feature-detect.1.5.1.js"
        onerror="window.__featureDetectFailed=true;console.error('[boot] wasm-feature-detect failed to load');"></script>
```

`onerror` fires on network failures (404, DNS, offline), CSP blocks, and bad MIME types. Without it, the downstream `ReferenceError` is the only signal.

### 2b. `waitForBlazor` polling

iOS Safari can leave `window.Blazor` undefined when the detection IIFE reaches `Blazor.start(...)`. Poll with a cap and a clear timeout error:

```js
function waitForBlazor(timeoutMs) {
  return new Promise(function (resolve, reject) {
    if (window.Blazor) { resolve(); return; }
    var start = Date.now();
    var iv = setInterval(function () {
      if (window.Blazor) { clearInterval(iv); resolve(); return; }
      if (window.__blazorLoaderFailed) {
        clearInterval(iv);
        reject(new Error('Blazor loader script failed (404 / CSP / network)'));
        return;
      }
      if (Date.now() - start > timeoutMs) {
        clearInterval(iv);
        reject(new Error('Timed out waiting for Blazor global after ' + timeoutMs + 'ms'));
        return;
      }
    }, 50);
  });
}
```

Call `await waitForBlazor(10000)` right before `Blazor.start(...)`. 10 seconds is generous — anything longer usually means a real failure.

### 2c. Safe default when feature detect fails

If the skill is combined with `blazor-wasm-simd-compatibility`, feature detect may fail to load (CSP, offline, CDN down). Default to the compat build instead of crashing:

```js
if (typeof wasmFeatureDetect === 'undefined' || window.__featureDetectFailed) {
  if (verboseStart) console.warn('[boot] wasm-feature-detect unavailable — falling back to compat build');
  forceCompatMode = true;
}
```

## Layer 3 — Eruda on `?debug=1`

[Eruda](https://github.com/liriliri/eruda) is a mobile DevTools console injected as a `<script>`. Gate it behind a query-string flag so production users never pay the download cost:

```html
<script>
  (function () {
    if (new URL(location.href).searchParams.get('debug') !== '1') return;
    var s = document.createElement('script');
    s.src = 'https://cdn.jsdelivr.net/npm/eruda';
    s.onload = function () { eruda.init(); };
    document.head.appendChild(s);
  })();
</script>
```

Place this **first** in `<head>`, before any Blazor scripts, so Eruda is ready before boot errors fire.

Self-host for offline PWAs or strict CSP:

```html
<script>
  (function () {
    if (new URL(location.href).searchParams.get('debug') !== '1') return;
    var s = document.createElement('script');
    s.src = 'eruda.min.js';
    s.onload = function () { eruda.init(); };
    document.head.appendChild(s);
  })();
</script>
```

Usage: tell the tester to open `https://yourapp.example.com/?debug=1&verboseStart=1`. Eruda's floating button opens a Chrome-style DevTools panel. The Network tab reveals 404s; the Console tab shows `[boot]` traces.

## Diagnostic symptom table

Run the app with `?debug=1&verboseStart=1` on the failing device and inspect the Network + Console tabs in Eruda:

| Symptom in Eruda | Likely cause | Fix |
|------------------|--------------|-----|
| `blazor.webassembly.<hash>.js` → 404 | Deploy incomplete, file missing on host, or FTP upload dropped files | Redeploy. Verify `_framework/` file list matches publish output. |
| `blazor.webassembly.<hash>.js` → 403 | Host blocks the new fingerprinted filename or MIME type | Add `.js` to allowed static extensions. Check server rewrite rules. |
| 200 on loader, but `Can't find variable: Blazor` | CSP blocks inline scripts, or Safari parser error | Check CSP `script-src`. Inspect response body — non-JS (HTML error page) served with 200. |
| `blazor.webassembly.js` (literal, no hash) requested instead of fingerprinted URL | `OverrideHtmlAssetPlaceholders` didn't run → HTML shell is stale/cached | Force revalidation (see below). |
| `_framework/dotnet.wasm` → `CompileError: at offset N: bad type U` | Jiterpreter on incompatible CPU | Use the SIMD compat build — see [blazor-wasm-simd-compatibility]. |
| `_frameworkCompat/icudt.dat` → 404 | Missing `.dat` MIME mapping | See blazor-wasm-simd-compatibility Step 3. |
| Nothing loads, no network activity | Service worker serving stale HTML | Unregister SW, clear site data, reload. |

## The stale-HTML trap

When you see `blazor.webassembly.js` (no fingerprint) in Eruda's network tab, the browser is running an **old HTML shell** that predates fingerprinted asset names. The shell was cached by:

- Service worker precache (PWA)
- CDN edge cache (Cloudflare, CloudFront)
- iOS Safari's aggressive back/forward cache
- In-app WebView HTTP cache

Fix at deploy time:

```html
<!-- In the <head>, before any asset references -->
<meta http-equiv="Cache-Control" content="no-cache, no-store, must-revalidate">
<meta http-equiv="Pragma" content="no-cache">
<meta http-equiv="Expires" content="0">
```

And on the server, send `Cache-Control: no-cache` for `index.html` specifically (not for `_framework/*`, which are content-hashed and safe to cache forever).

For PWAs, bump the service-worker version on every publish so the new shell replaces the old one on next load.

## Complete minimal example

Order matters — Eruda first, then Blazor loader with `onerror`, then detection IIFE last:

```html
<head>
  <meta http-equiv="Cache-Control" content="no-cache, no-store, must-revalidate">

  <!-- Layer 3: Eruda on demand -->
  <script>
    (function () {
      if (new URL(location.href).searchParams.get('debug') !== '1') return;
      var s = document.createElement('script');
      s.src = 'https://cdn.jsdelivr.net/npm/eruda';
      s.onload = function () { eruda.init(); };
      document.head.appendChild(s);
    })();
  </script>
</head>
<body>
  <!-- Layer 1: visible error UI -->
  <div id="blazor-error-ui" style="display:none;position:fixed;bottom:0;left:0;right:0;
       background:#b91c1c;color:#fff;padding:1rem;z-index:99999;font:14px/1.5 system-ui;">
    An unhandled error has occurred.
    <a href="." class="reload" style="color:#fff;">Reload</a>
  </div>

  <!-- Layer 2a: loader with onerror -->
  <script src="_framework/blazor.webassembly#[.{fingerprint}].js"
          autostart="false"
          onerror="window.__blazorLoaderFailed=true;"></script>

  <script>
    function showBootError(msg) { /* Layer 1 body — see above */ }
    function waitForBlazor(timeoutMs) { /* Layer 2b body — see above */ }

    window.addEventListener('error', function (e) {
      if (e && e.message && /Blazor|WebAssembly|CompileError/i.test(e.message)) {
        showBootError('Runtime error: ' + e.message);
      }
    });

    (async () => {
      try {
        var verboseStart = new URL(location.href).searchParams.get('verboseStart') === '1';
        await waitForBlazor(10000);
        Blazor.start({
          loadBootResource: function (type, name, defaultUri) {
            if (verboseStart) console.log('[boot] load', type, name, defaultUri);
          }
        });
      } catch (err) {
        showBootError('Startup failed: ' + (err && err.message ? err.message : err));
      }
    })();
  </script>
</body>
```

## Verification

On the failing device, load:

```
https://<domain>/?debug=1&verboseStart=1
```

Expected:

- Eruda's floating button appears bottom-right
- Console tab shows `[boot] userAgent ...` and one of the `[boot] load` lines per resource
- Network tab shows every `_framework/*` request with 200 status and fingerprinted names
- If any resource fails, the red error bar appears with a specific message

If none of the above appears, Eruda itself failed to load — check CSP `script-src` for `cdn.jsdelivr.net` or switch to self-hosted.

## Combining with other skills

- [`blazor-wasm-simd-compatibility`](../blazor-wasm-simd-compatibility/SKILL.md) — Layer 2c (safe default when feature detect fails) slots directly into that skill's Step 2 detection IIFE. The symptom table's `CompileError` and `icudt.dat` 404 rows both point back to that skill.

## Further reading

- Eruda docs: https://github.com/liriliri/eruda
- Safari remote debugging (real DevTools over USB, when available): https://webkit.org/web-inspector/enabling-web-inspector/
- Chrome DevTools for Android: https://developer.chrome.com/docs/devtools/remote-debugging/
