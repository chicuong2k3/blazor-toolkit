---
name: blazor-wasm-simd-compatibility
description: Detect WebAssembly SIMD, exception-handling, and jiterpreter support at runtime in Blazor WASM (.NET 8+) and transparently fall back to a compatibility build on unsupported browsers or CPUs.
compatibility: dotnet>=8.0 (app), dotnet>=10.0 (verifier script), wasm-feature-detect>=1.5.1
---

# Blazor WASM SIMD Compatibility

## When to use this skill

Use this skill when:

- Building a Blazor WebAssembly app targeting .NET 8 or newer (.NET 8 enables SIMD by default).
- Users report a blank page, `CompileError`, `bad type`, or silent startup failure in some browsers/devices but not others.
- Telemetry shows crashes on older CPUs (e.g. AMD Phenom II, pre-SSE4 Intel), older Android builds, or certain Firefox versions that lack WebAssembly SIMD.
- You want the performance benefits of SIMD + exception handling on modern devices **without** losing compatibility with old ones.
- You are shipping a Blazor PWA and need the service worker to cache the correct build.

Do **not** use this skill if the project targets .NET 7 or earlier — SIMD behavior and build flags differ.

## Root cause recap

.NET 8 Blazor WASM enables two features by default that break on some platforms:

- `WasmEnableSIMD` — requires both a CPU with SIMD (SSE4.1+/NEON) and a browser that implements WebAssembly SIMD.
- `WasmEnableExceptionHandling` — WebAssembly exception-handling proposal, not universal.
- `BlazorWebAssemblyJiterpreter` — can throw `MONO_WASM: get_Cache:0 code generation failed: CompileError: at offset N: bad type U` on incompatible hardware, then self-disable with `Disabling jiterpreter after 2 failures`.

If any of these are unsupported at runtime, the app fails **before** any C# code runs, so in-app error handling cannot rescue it. Detection must happen in JavaScript before `Blazor.start`.

## Decision: pick one approach

| Option | When to choose |
|--------|----------------|
| **Option 1 — Disable SIMD globally** | Simplest. Use when the audience includes low-end hardware and you do not need max performance. One build, no JS detection. |
| **Option 2 — Dual build + runtime detection** | Preferred. Modern devices get SIMD + exception handling + jiterpreter. Old devices get a compatibility build transparently. Required when shipping a PWA. |

## Option 1 — disable SIMD globally

Add to the Blazor WASM `.csproj` inside a `<PropertyGroup>`:

```xml
<PropertyGroup>
  <WasmEnableSIMD>false</WasmEnableSIMD>
  <WasmEnableExceptionHandling>false</WasmEnableExceptionHandling>
  <BlazorWebAssemblyJiterpreter>false</BlazorWebAssemblyJiterpreter>
</PropertyGroup>
```

Publish normally. No JavaScript changes required.

## Option 2 — dual build with runtime detection

High-level plan:

1. Add a `ReleaseCompat` build configuration that disables SIMD + jiterpreter + WASM exceptions.
2. Publish twice — once as `Release` (SIMD build), once as `ReleaseCompat` (compat build).
3. Merge the compat build's `_framework/` into the release build as `_frameworkCompat/`.
4. In the host HTML, detect SIMD/exceptions in JS and remap `_framework/` → `_frameworkCompat/` via `loadBootResource` when needed.
5. For PWAs, mirror the detection in the service worker.

### Step 1 — .csproj configuration

Add a conditional `PropertyGroup` to the Blazor WASM `.csproj`:

```xml
<PropertyGroup Condition=" '$(Configuration)' == 'ReleaseCompat' ">
  <WasmEnableSIMD>false</WasmEnableSIMD>
  <BlazorWebAssemblyJiterpreter>false</BlazorWebAssemblyJiterpreter>
  <WasmEnableExceptionHandling>false</WasmEnableExceptionHandling>
</PropertyGroup>
```

Leave the default (SIMD-enabled) behavior intact for `Release`.

### Step 2 — host HTML: disable autostart and detect features

Edit `wwwroot/index.html` (Blazor WebAssembly Standalone) or `App.razor`/`_Host.cshtml` for a Blazor Web App. Replace the Blazor bootstrap script block so it does not autostart:

```html
<!-- autostart=false so we can detect support and choose the build folder.
     On .NET 9+, the #[.{fingerprint}] placeholder is substituted at publish time.
     For .NET 8, use literal "_framework/blazor.webassembly.js" and rely on meta
     cache-control to bust stale shells. -->
<script src="_framework/blazor.webassembly#[.{fingerprint}].js"
        autostart="false"
        onerror="window.__blazorLoaderFailed=true;console.error('[boot] Blazor loader script failed to load');"></script>

<!-- wasm-feature-detect from GoogleChromeLabs; host it locally.
     https://github.com/GoogleChromeLabs/wasm-feature-detect -->
<script src="wasm-feature-detect.1.5.1.js"
        onerror="window.__featureDetectFailed=true;console.error('[boot] wasm-feature-detect failed to load');"></script>

<script>
  // Blazor WASM startup references BigInt64Array/BigUint64Array symbols before actually using them.
  // Stub them so detection runs on very old engines without crashing.
  if (!globalThis.BigInt64Array) globalThis.BigInt64Array = function () { };
  if (!globalThis.BigUint64Array) globalThis.BigUint64Array = function () { };

  (async () => {
    try {
      const url = new URL(location.href);
      const verboseStart = url.searchParams.get('verboseStart') === '1';
      let forceCompatMode = url.searchParams.get('forceCompatMode') === '1';

      // Safe default: if feature-detect failed to load (CSP / offline / CDN down),
      // assume the worst and use the compat build rather than crashing.
      if (typeof wasmFeatureDetect === 'undefined' || window.__featureDetectFailed) {
        if (verboseStart) console.warn('[boot] wasm-feature-detect unavailable — falling back to compat build');
        forceCompatMode = true;
      }

      const supportsSimd = forceCompatMode ? false : await wasmFeatureDetect.simd();
      const supportsExceptions = forceCompatMode ? false : await wasmFeatureDetect.exceptions();
      const useCompatMode = !supportsSimd || !supportsExceptions || forceCompatMode;

      if (verboseStart) {
        console.log('[boot] supportsSimd', supportsSimd);
        console.log('[boot] supportsExceptions', supportsExceptions);
        console.log('[boot] useCompatMode', useCompatMode);
        console.log('[boot] userAgent', navigator.userAgent);
      }

      const webAssemblyConfig = {
        loadBootResource: (type, name, defaultUri, integrity) => {
          if (verboseStart) console.log('[boot] load', type, name, defaultUri);
          if (useCompatMode) return defaultUri.replace('_framework/', '_frameworkCompat/');
        },
      };

      // Pick the right Blazor.start shape based on which loader script is present.
      const getRuntimeType = () => {
        for (const s of document.scripts) {
          if (s.src.indexOf('_framework/blazor.web') !== -1) return 'united';
          if (s.src.indexOf('_framework/blazor.webassembly') !== -1) return 'wasm';
        }
        return '';
      };

      const runtimeType = getRuntimeType();
      if (runtimeType === 'united') {
        Blazor.start({ webAssembly: webAssemblyConfig });
      } else {
        Blazor.start(webAssemblyConfig);
      }
    } catch (err) {
      // Surface startup failures — on mobile without DevTools, the user would otherwise see a blank page.
      // See the blazor-wasm-mobile-boot-debugging skill for a full visible-error UI + Eruda integration.
      console.error('[boot] Startup failed:', err);
    }
  })();
</script>
```

Key points:

- `autostart="false"` is required — otherwise Blazor boots before detection runs.
- `#[.{fingerprint}]` is the .NET 9+ content-hash placeholder. On .NET 8, use the literal filename and pair with `<meta http-equiv="Cache-Control" content="no-cache">` so stale HTML shells don't request vanished assets.
- The `BigInt64Array` / `BigUint64Array` stubs exist **only** so the detection path does not die on ancient engines. They are never actually called at runtime.
- `loadBootResource` returning `undefined` means "use the default URI" — so modern browsers hit `_framework/` untouched.
- `onerror` on the loader `<script>` tags is cheap insurance — without it, a 404 or CSP block silently produces `ReferenceError: Can't find variable: Blazor` later.
- `?forceCompatMode=1` and `?verboseStart=1` are useful debugging query-string flags.
- The `try/catch` wrapper is the minimum for surfacing errors. For mobile users with no DevTools, combine this skill with [`blazor-wasm-mobile-boot-debugging`](../blazor-wasm-mobile-boot-debugging/SKILL.md) to get a visible error UI, `waitForBlazor` polling, and on-demand Eruda.

### Step 3 — ASP.NET Core hosted: allow `.dat` files

If the Blazor WASM client is hosted by an ASP.NET Core server, `icudt.dat` inside `_frameworkCompat/` will 404 unless static files are configured. In the server `Program.cs`:

```csharp
using Microsoft.AspNetCore.StaticFiles;

var provider = new FileExtensionContentTypeProvider();
provider.Mappings[".dat"] = "application/octet-stream";

app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = provider
});
```

Standalone Blazor WASM hosted on static hosts (GitHub Pages, S3, Nginx, etc.) may need an equivalent MIME mapping for `.dat`.

### Step 3.5 — CI: install `wasm-tools` workload

Publishing `ReleaseCompat` **forces emscripten to relink the native runtime** (the compat build no longer matches the prebuilt SIMD runtime pack shipped with .NET). This requires the `wasm-tools` workload.

- Local dev machines usually already have it from prior Blazor work — the build "just works" there.
- **GitHub-hosted runners (`ubuntu-latest`, `windows-latest`, `macos-latest`) do NOT have it pre-installed.** Publishing fails with:

  ```
  error NETSDK1147: To build this project, the following workloads must be installed: wasm-tools
  ```

Add this step to the CI workflow **immediately after `actions/setup-dotnet`** and **before any `dotnet publish`**:

```yaml
- name: Install wasm-tools workload
  run: dotnet workload install wasm-tools
```

> You only need this when building `ReleaseCompat`. The default `Release` build uses the prebuilt runtime pack and does not trigger relinking. A CI matrix that only builds `Release` can skip it.

If CI publish exits with `NETSDK1147`, the missing workload — not the csproj or host-HTML config — is the root cause.

Optional: cache `~/.dotnet/sdk-manifests` and `~/.dotnet/packs` via `actions/cache` to shave ~1–2 min off subsequent runs.

### Step 4 — publish script

Build twice, merge outputs.

`publish.sh` (Linux/macOS):

```bash
#!/usr/bin/env bash
set -euo pipefail

# 1) Normal build (SIMD + jiterpreter enabled)
dotnet publish --nologo --configuration Release --output "bin/Publish"

# 2) Compat build (SIMD + jiterpreter + WASM EH disabled)
dotnet publish --nologo --no-restore --configuration ReleaseCompat --output "bin/PublishCompat"

# 3) Merge: copy compat _framework into main build as _frameworkCompat
mkdir -p "bin/Publish/wwwroot/_frameworkCompat"
cp -R "bin/PublishCompat/wwwroot/_framework/." "bin/Publish/wwwroot/_frameworkCompat/"

# 4) PWA only — copy compat service-worker-assets.js
if [ -f "bin/PublishCompat/wwwroot/service-worker-assets.js" ]; then
  cp "bin/PublishCompat/wwwroot/service-worker-assets.js" \
     "bin/Publish/wwwroot/service-worker-assets-compat.js"
fi
```

`publish.bat` (Windows):

```bat
REM Normal build with SIMD + jiterpreter (defaults)
dotnet publish --nologo --configuration Release --output "bin\Publish"

REM Compat build with SIMD, jiterpreter, and WASM exceptions disabled
dotnet publish --nologo --no-restore --configuration ReleaseCompat --output "bin\PublishCompat"

REM Merge compat _framework into main build
xcopy /I /E /Y "bin\PublishCompat\wwwroot\_framework" "bin\Publish\wwwroot\_frameworkCompat"

REM PWA: copy compat service-worker-assets.js alongside the default one
copy /Y "bin\PublishCompat\wwwroot\service-worker-assets.js" ^
        "bin\Publish\wwwroot\service-worker-assets-compat.js"
```

Deploy `bin/Publish/` (or `bin\Publish\`). Do not deploy `PublishCompat` directly.

### Step 5 — PWA service worker (PWAs only)

If the app is a PWA, the service worker also needs SIMD-aware caching — Option 2 above only covers the main document. See [PWA.md](PWA.md) for the service worker implementation and the extra publish-script step that copies `service-worker-assets-compat.js`.

## Verification checklist

After publishing, run the bundled verifier from the project root. It is a .NET 10 file-based app — requires the .NET 10 SDK (or newer), which you almost certainly already have since you just ran `dotnet publish`:

```bash
dotnet run scripts/verify_publish.cs bin/Publish/wwwroot
# PWA project — enforce service-worker-assets-compat.js check:
dotnet run scripts/verify_publish.cs bin/Publish/wwwroot --pwa
```

On Linux/macOS the shebang (`#!/usr/bin/env dotnet run`) also lets you invoke it directly after `chmod +x scripts/verify_publish.cs`.

Exit codes: `0` all PASS (WARN allowed) · `1` one or more FAIL · `2` bad invocation. Runs on Linux, macOS, and Windows. Covers the static checks below automatically:

- `_framework/` and `_frameworkCompat/` both exist and contain `dotnet*.wasm`
- `icudt*.dat` present in both (WARN-only; absence is OK with `<InvariantGlobalization>true</InvariantGlobalization>`)
- File-set parity between the two builds (drift = stale compat build, integrity checks will fail)
- `wasm-feature-detect*.js` self-hosted at the publish root
- `service-worker-assets-compat.js` present when PWA artifacts are detected or `--pwa` is passed

Manual checks the verifier cannot do:

- [ ] Loading the app with `?forceCompatMode=1&verboseStart=1` boots from `_frameworkCompat/` and the app runs.
- [ ] Loading normally on a modern browser boots from `_framework/` (check DevTools Network tab).
- [ ] Hard refresh + offline reload works for PWAs in both modes.
- [ ] Server returns `application/octet-stream` for `.dat` under `_frameworkCompat/` (ASP.NET Core hosted or static host configured).

## Further reading

- [PWA.md](PWA.md) — SIMD-aware service worker for PWA projects.
- [REFERENCE.md](REFERENCE.md) — testing matrix, common pitfalls, diagnostic flags, error-signature lookup, and external references. Load when debugging a failing compat setup or planning cross-browser coverage.
- [scripts/verify_publish.cs](scripts/verify_publish.cs) — the cross-platform verifier invoked above (.NET 10 file-based app).
