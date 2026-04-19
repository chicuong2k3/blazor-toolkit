# Blazor Toolkit — Claude Code Plugin

A [Claude Code](https://github.com/anthropics/claude-code) plugin bundling skills for Blazor development. Install once, get all included skills.

## Included skills

| Skill | What it does |
|-------|--------------|
| [`blazor-wasm-simd-compatibility`](skills/blazor-wasm-simd-compatibility/SKILL.md) | Detect WebAssembly SIMD / exception-handling / jiterpreter support at runtime and transparently fall back to a compatibility build on unsupported browsers or CPUs. Covers .csproj config, runtime detection, dual-publish scripts, PWA service worker, and a cross-platform publish verifier. |

More skills will land here over time. Each one is self-contained under `skills/<name>/`.

## Install

### Option 1 — via `/plugin` (once listed on a marketplace)

Inside Claude Code:

```
/plugin marketplace add <marketplace-owner>/<marketplace-repo>
/plugin install blazor-toolkit
```

### Option 2 — clone directly (no marketplace needed)

```bash
# User scope — available in every project
git clone https://github.com/chicuong2k3/blazor-toolkit \
  ~/.claude/plugins/blazor-toolkit

# Project scope — this repo only
git clone https://github.com/chicuong2k3/blazor-toolkit \
  .claude/plugins/blazor-toolkit
```

Claude picks up the plugin on the next session.

## Usage

Once installed, just ask Claude in natural language. Each skill self-describes when to activate — Claude will pick the right one based on the question.

Example prompts that activate the SIMD compatibility skill:

- *"My Blazor WASM app is blank on older Android phones — help me fix it."*
- *"Set up SIMD fallback for this Blazor Web App."*
- *"I'm seeing `CompileError: bad type U` in production. Fix it."*
- *"My PWA service worker caches the wrong build for Firefox users."*

After publishing a Blazor WASM app set up with SIMD fallback, run the bundled verifier:

```bash
dotnet run skills/blazor-wasm-simd-compatibility/scripts/verify_publish.cs \
  bin/Publish/wwwroot

# PWA projects:
dotnet run skills/blazor-wasm-simd-compatibility/scripts/verify_publish.cs \
  bin/Publish/wwwroot --pwa
```

## Layout

```
blazor-toolkit/
├── .claude-plugin/
│   └── plugin.json                         # Plugin manifest
├── skills/
│   └── blazor-wasm-simd-compatibility/
│       ├── SKILL.md                        # Main skill (decision flow, .csproj, HTML, publish)
│       ├── PWA.md                          # Loaded for PWA projects (service worker)
│       ├── REFERENCE.md                    # Loaded when debugging (pitfalls, error lookup)
│       └── scripts/
│           └── verify_publish.cs           # .NET 10 cross-platform verifier
├── README.md
└── LICENSE
```

## Requirements

Per-skill requirements are listed inside each `SKILL.md`. The SIMD compatibility skill needs:

- **Blazor app:** .NET 8 SDK or newer.
- **Verifier script:** .NET 10 SDK or newer (for the file-based apps feature). App targeting is independent — a .NET 8 project can still run the verifier if the .NET 10 SDK is installed side-by-side.
- **Runtime dependency:** [wasm-feature-detect](https://github.com/GoogleChromeLabs/wasm-feature-detect) ≥ 1.5.1, self-hosted (not from a CDN, or offline PWAs break).

## Contributing

Adding a new skill to this plugin:

1. Create `skills/<new-skill-name>/SKILL.md` with valid frontmatter (`name`, `description`).
2. Add supplementary files alongside (`REFERENCE.md`, scripts, etc.).
3. Add a row to the "Included skills" table above.
4. Open a pull request.

## License

MIT — see [LICENSE](LICENSE).
