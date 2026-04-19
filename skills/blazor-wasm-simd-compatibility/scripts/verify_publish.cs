#!/usr/bin/env dotnet run
// verify_publish.cs — cross-platform verifier for Blazor WASM SIMD-compat dual publish.
//
// Requires: .NET 10 SDK or newer (file-based apps feature).
//
// Usage:
//   dotnet run verify_publish.cs                          # defaults to ./bin/Publish/wwwroot
//   dotnet run verify_publish.cs path/to/wwwroot
//   dotnet run verify_publish.cs path/to/wwwroot --pwa    # enforce PWA compat artifacts
//
// On Linux/macOS the shebang lets you run it directly:
//   chmod +x verify_publish.cs && ./verify_publish.cs bin/Publish/wwwroot
//
// Exit codes: 0 all PASS (WARN allowed) · 1 one or more FAIL · 2 bad invocation.

using System.Text.RegularExpressions;

var flagSet = args.Where(a => a.StartsWith("--")).ToHashSet();
var positional = args.Where(a => !a.StartsWith("--")).ToArray();

var publishRoot = Path.GetFullPath(
    positional.Length > 0 ? positional[0] : Path.Combine("bin", "Publish", "wwwroot"));
var requirePwa = flagSet.Contains("--pwa");

int fails = 0, warns = 0;

void Report(string level, string name, string? detail = null)
{
    var tag = level.PadRight(4);
    Console.WriteLine(detail is null ? $"{tag} {name}" : $"{tag} {name} — {detail}");
    if (level == "FAIL") fails++;
    if (level == "WARN") warns++;
}

string[] Match(string dir, string pattern)
{
    if (!Directory.Exists(dir)) return [];
    var re = new Regex(pattern);
    return new DirectoryInfo(dir).EnumerateFiles()
        .Where(f => re.IsMatch(f.Name))
        .Select(f => f.Name)
        .ToArray();
}

HashSet<string> Entries(string dir) =>
    Directory.Exists(dir)
        ? new DirectoryInfo(dir).EnumerateFileSystemInfos().Select(i => i.Name).ToHashSet()
        : new HashSet<string>();

// --- Preconditions ----------------------------------------------------------

if (!Directory.Exists(publishRoot))
{
    Console.Error.WriteLine($"ERROR: publish root not found: {publishRoot}");
    Console.Error.WriteLine("Pass a path: dotnet run verify_publish.cs path/to/wwwroot");
    Environment.Exit(2);
}

Console.WriteLine($"Verifying: {publishRoot}{(requirePwa ? " (PWA mode)" : "")}\n");

var fw = Path.Combine(publishRoot, "_framework");
var fwc = Path.Combine(publishRoot, "_frameworkCompat");

// --- Directory presence -----------------------------------------------------

Report(Directory.Exists(fw) ? "PASS" : "FAIL",
    Directory.Exists(fw) ? "_framework/ exists" : "_framework/ missing",
    Directory.Exists(fw) ? null : "did `dotnet publish -c Release` run?");

Report(Directory.Exists(fwc) ? "PASS" : "FAIL",
    Directory.Exists(fwc) ? "_frameworkCompat/ exists" : "_frameworkCompat/ missing",
    Directory.Exists(fwc) ? null
        : "copy bin/PublishCompat/wwwroot/_framework/ to bin/Publish/wwwroot/_frameworkCompat/");

// --- dotnet.wasm in both builds (dotnet.wasm on <.NET 8, dotnet.native.wasm on .NET 8+) ---

foreach (var (label, dir) in new[] { ("_framework", fw), ("_frameworkCompat", fwc) })
{
    if (!Directory.Exists(dir)) continue;
    var hits = Match(dir, @"^dotnet.*\.wasm$");
    if (hits.Length > 0)
        Report("PASS", $"{label}/ contains dotnet*.wasm", string.Join(", ", hits));
    else
        Report("FAIL", $"{label}/ has no dotnet*.wasm", "build artifact missing or corrupted");
}

// --- icudt*.dat in both builds (absent is OK with InvariantGlobalization) ---

foreach (var (label, dir) in new[] { ("_framework", fw), ("_frameworkCompat", fwc) })
{
    if (!Directory.Exists(dir)) continue;
    var hits = Match(dir, @"^icudt.*\.dat$");
    if (hits.Length > 0)
        Report("PASS", $"{label}/ contains icudt*.dat", string.Join(", ", hits));
    else
        Report("WARN", $"{label}/ has no icudt*.dat",
            "OK if <InvariantGlobalization>true</InvariantGlobalization>, otherwise missing");
}

// --- File-set parity between builds (drift → integrity check failures) -----

if (Directory.Exists(fw) && Directory.Exists(fwc))
{
    var fwSet = Entries(fw);
    var fwcSet = Entries(fwc);
    var onlyInFw = fwSet.Except(fwcSet).ToArray();
    var onlyInFwc = fwcSet.Except(fwSet).ToArray();
    if (onlyInFw.Length == 0 && onlyInFwc.Length == 0)
    {
        Report("PASS", "_framework/ and _frameworkCompat/ have the same file set");
    }
    else
    {
        var parts = new List<string>();
        if (onlyInFw.Length > 0)
            parts.Add($"only in _framework: {string.Join(", ", onlyInFw.Take(5))}{(onlyInFw.Length > 5 ? "…" : "")}");
        if (onlyInFwc.Length > 0)
            parts.Add($"only in _frameworkCompat: {string.Join(", ", onlyInFwc.Take(5))}{(onlyInFwc.Length > 5 ? "…" : "")}");
        Report("WARN", "file-set drift between builds",
            $"{string.Join(" · ", parts)} — rerun full publish script");
    }
}

// --- wasm-feature-detect self-hosted ---------------------------------------

var wfd = Match(publishRoot, @"^wasm-feature-detect.*\.js$");
if (wfd.Length > 0)
    Report("PASS", "wasm-feature-detect*.js self-hosted", string.Join(", ", wfd));
else
    Report("FAIL", "wasm-feature-detect*.js not found at publish root",
        "self-host a copy — CDN breaks offline PWAs");

// --- PWA-specific artifacts ------------------------------------------------

var swPublished = Path.Combine(publishRoot, "service-worker.published.js");
var swAssets = Path.Combine(publishRoot, "service-worker-assets.js");
var swAssetsCompat = Path.Combine(publishRoot, "service-worker-assets-compat.js");
var looksLikePwa = File.Exists(swPublished) || File.Exists(swAssets);

if (requirePwa || looksLikePwa)
{
    var mode = requirePwa ? "required" : "detected";
    Report(File.Exists(swAssets) ? "PASS" : "FAIL",
        $"service-worker-assets.js {(File.Exists(swAssets) ? "present" : "missing")} (PWA {mode})");
    Report(File.Exists(swAssetsCompat) ? "PASS" : "FAIL",
        $"service-worker-assets-compat.js {(File.Exists(swAssetsCompat) ? "present" : "missing")} (PWA {mode})",
        File.Exists(swAssetsCompat) ? null
            : "copy bin/PublishCompat/wwwroot/service-worker-assets.js to bin/Publish/wwwroot/service-worker-assets-compat.js");
}
else
{
    Report("WARN", "no service-worker.published.js detected — skipping PWA checks",
        "pass --pwa to enforce anyway");
}

// --- Summary ---------------------------------------------------------------

Console.WriteLine();
if (fails > 0)
{
    Console.WriteLine($"FAIL: {fails} failing check(s), {warns} warning(s)");
    Environment.Exit(1);
}
Console.WriteLine($"OK: 0 failures, {warns} warning(s)");
