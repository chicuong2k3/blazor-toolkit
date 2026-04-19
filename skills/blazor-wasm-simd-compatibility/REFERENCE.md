# Reference — testing, pitfalls, and external links

Supplementary material for [SKILL.md](SKILL.md). Load this file when debugging a failing compat setup, planning a test matrix, or looking up the upstream projects.

## Testing matrix

SIMD support fragments across browser, engine version, and CPU. Recommended minimum test coverage:

- **Modern path:** Chromium ≥ 91, Firefox ≥ 89, Safari ≥ 16.4 on an x86-64-v2 or arm64 CPU.
- **Compat path, old CPU:** Any browser on a pre-SSE4.1 x86 CPU (e.g. AMD Phenom II, early Core 2).
- **Compat path, old mobile:** Firefox on Android 9 — historically reports no SIMD even when the CPU supports it.
- **Compat path, forced:** `?forceCompatMode=1` on any device (smoke test the compat build itself).

BrowserStack, Sauce Labs, or LambdaTest cover the first three cheaply. For open source, BrowserStack grants free plans.

## Common pitfalls

- **Forgetting `autostart="false"`** — Blazor boots before detection runs, so you always hit `_framework/` and SIMD-less devices fail.
- **Using the wrong script tag for the hosting model** — `blazor.webassembly.js` for Standalone, `blazor.web.js` for Blazor Web App. The `getRuntimeType()` helper in SKILL.md Step 2 picks the right `Blazor.start` shape.
- **CDN-hosted `wasm-feature-detect`** — breaks offline PWAs. Self-host it.
- **Missing `.dat` MIME type** — `icudt.dat` 404s from `_frameworkCompat/` under ASP.NET Core hosted or strict static hosts. See SKILL.md Step 3.
- **Skipping jiterpreter in the compat build** — leads to `MONO_WASM: get_Cache:0 code generation failed: CompileError: at offset N: bad type U` followed by `Disabling jiterpreter after 2 failures`. Set `<BlazorWebAssemblyJiterpreter>false</BlazorWebAssemblyJiterpreter>` in `ReleaseCompat`.
- **Forgetting to rebuild both configurations when assets change** — stale `_frameworkCompat/` will 404 on integrity checks because hashes drift. Always run the full publish script.
- **Subpath hosting** — set `const base = '/your-subpath/';` in the service worker and ensure `<base href="...">` in `index.html` matches.
- **NETSDK1147 in CI** — `ReleaseCompat` relinks the native runtime whenever SIMD/EH defaults change, which requires the `wasm-tools` workload. Install it in CI after `actions/setup-dotnet` with `dotnet workload install wasm-tools`. Cache `~/.dotnet/sdk-manifests` and `~/.dotnet/packs` across runs to shave ~1–2 min off publish time. Local machines usually already have the workload from prior Blazor work, which is why the failure only surfaces in CI.

## Diagnostic query-string flags

Both flags are implemented by the Step 2 detection script:

- `?verboseStart=1` — log detection results and every `loadBootResource` call to the console.
- `?forceCompatMode=1` — bypass detection and always load the compat build. Use to verify `_frameworkCompat/` works on modern browsers.

Combine them: `?verboseStart=1&forceCompatMode=1`.

## Error signatures → likely cause

| Symptom | Likely cause |
|---------|--------------|
| Blank page, no console error | Detection script crashed before `Blazor.start` — check `BigInt64Array` stubs are present. |
| `CompileError: at offset N: bad type U` | Jiterpreter hit unsupported hardware. Set `<BlazorWebAssemblyJiterpreter>false</BlazorWebAssemblyJiterpreter>` in `ReleaseCompat`. |
| `Disabling jiterpreter after 2 failures` | Same as above. Self-disable worked but first two requests already failed. |
| 404 on `_frameworkCompat/icudt.dat` | Missing MIME mapping for `.dat`. See SKILL.md Step 3. |
| Integrity check failure on `_frameworkCompat/*` | Stale compat build — rerun the full publish script. |
| PWA works online, fails offline | `wasm-feature-detect` loaded from CDN, or `.dat` missing from `offlineAssetsInclude`. See [PWA.md](PWA.md). |

## External references

- Example repo: https://github.com/LostBeard/BlazorWASMSIMDDetectExample
- Feature detection library: https://github.com/GoogleChromeLabs/wasm-feature-detect
- Blazor boot resource API: https://learn.microsoft.com/en-us/aspnet/core/blazor/fundamentals/startup#load-boot-resources
