using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace DshLauncher;

/// <summary>1 つのプラグイン（<c>~/.dsh/profiles/&lt;profile&gt;/package.json</c> の依存）。</summary>
internal sealed class PluginEntry
{
    public string Name { get; set; } = "";
    /// <summary>package.json に書かれている指定子（<c>0.3.39</c> / <c>github:…#v1</c> / <c>link:…</c>）。</summary>
    public string Spec { get; set; } = "";
    /// <summary>インストール済みの版。読めないときは null。</summary>
    public string? Version { get; set; }
    /// <summary>registry の最新版。ピン留め（github / tgz / link）や取得失敗では null。</summary>
    public string? Latest { get; set; }
    /// <summary>dist-tags の <c>latest</c>。DSH と非互換なら <see cref="Latest"/> より新しくても採用しない。</summary>
    public string? LatestPublished { get; set; }
    /// <summary><see cref="LatestPublished"/> を採用できない理由（例: <c>DSH &gt;=0.3.0-alpha.1</c>）。</summary>
    public string? Blocked { get; set; }

    /// <summary>registry の版指定（github / tgz / link ではない）。</summary>
    public bool FromRegistry => !(Spec.StartsWith("link:", StringComparison.OrdinalIgnoreCase)
        || Spec.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
        || Spec.StartsWith("github:", StringComparison.OrdinalIgnoreCase)
        || Spec.StartsWith("git+", StringComparison.OrdinalIgnoreCase)
        || Spec.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || Spec.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || Spec.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase));

    /// <summary>最新版があり、それより古い。</summary>
    public bool Outdated => FromRegistry && Latest is not null
        && (Version is null || DshUpdates.Compare(Latest, Version) > 0);

    /// <summary>registry の latest より新しい（alpha などを先行導入している）。</summary>
    public bool Ahead => FromRegistry && Latest is not null && Version is not null
        && DshUpdates.Compare(Version, Latest) > 0;

    /// <summary>dist-tags の latest は DSH と非互換なので、1つ前の互換版を案内している。</summary>
    public bool OlderThanLatest => FromRegistry && Latest is not null && LatestPublished is not null
        && DshUpdates.Compare(LatestPublished, Latest) > 0;

    /// <summary>dist-tags の latest はあるが、この DSH で使える版が見つからない。</summary>
    public bool IncompatibleLatest => FromRegistry && Latest is null && LatestPublished is not null;

    [JsonIgnore]
    public string InstalledText => Version ?? "未導入";

    /// <summary>右側に出す版の説明（<c>0.32.1 → 0.33.0</c> / <c>先行版</c> / <c>GitHub</c>）。</summary>
    [JsonIgnore]
    public string VersionText
    {
        get
        {
            if (!FromRegistry)
            {
                return Version is null ? SourceLabel : $"{Version} · {SourceLabel}";
            }

            if (Latest is null)
            {
                if (LatestPublished is not null)
                {
                    return Version is null ? $"最新 {LatestPublished} は非互換" : $"{Version} · 対応する版がありません";
                }
                return Version is null ? "—" : $"{Version} · 最新を確認できません";
            }

            if (Outdated)
            {
                return $"{InstalledText} → {Latest}";
            }

            if (Ahead) return $"{Version} · 先行版";
            return OlderThanLatest ? $"{Version} · 最新の互換版" : $"{Version} · 最新";
        }
    }

    [JsonIgnore]
    public string SourceLabel => Spec.StartsWith("github:", StringComparison.OrdinalIgnoreCase)
        ? "GitHub"
        : Spec.StartsWith("link:", StringComparison.OrdinalIgnoreCase) || Spec.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            ? "ローカル"
            : Spec.StartsWith("http", StringComparison.OrdinalIgnoreCase) || Spec.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
                ? "アーカイブ"
                : "npm";
}

/// <summary>1 マシンのプラグイン一覧と、最新版の確認結果。</summary>
internal sealed class PluginReport
{
    public string Profile { get; set; } = "";
    /// <summary>そのマシンの DSH 版（プラグインの互換ゲートを判定する基準）。</summary>
    public string? DshVersion { get; set; }
    public string? Directory { get; set; }
    public string? Error { get; set; }
    public List<PluginEntry> Packages { get; set; } = new();

    [JsonIgnore]
    public int OutdatedCount => Packages.Count(package => package.Outdated);

    [JsonIgnore]
    public bool HasPackages => Packages.Count > 0;
}

/// <summary>
/// プラグインの版を読み、registry の最新版と比べる。
/// 読み取りは 1 本の node スクリプトにまとめ、ローカルと SSH 先で同じものを使う。
/// </summary>
internal static class Plugins
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (LatestChoice Choice, DateTime At)> LatestCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan LatestTtl = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions ProbeJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>そのマシンのプラグインを読み、registry の最新版を付けて返す。</summary>
    public static async Task<PluginReport> CheckAsync(Machine machine, Action<string>? progress = null)
    {
        progress?.Invoke("プラグインの一覧を読み込み中…");
        var probe = ProbeAsync(machine);
        var runtime = RuntimeVersionAsync(machine);
        await Task.WhenAll(new Task[] { probe, runtime }).ConfigureAwait(false);
        var report = await probe.ConfigureAwait(false);
        report.DshVersion = await runtime.ConfigureAwait(false);

        if (report.Error is not null)
        {
            return report;
        }

        var registry = report.Packages.Where(package => package.FromRegistry).ToList();
        if (registry.Count > 0)
        {
            var done = 0;
            await Task.WhenAll(registry.Select(async entry =>
            {
                var choice = await LatestAsync(entry.Name, report.DshVersion).ConfigureAwait(false);
                entry.Latest = choice.Version;
                entry.LatestPublished = choice.Published;
                entry.Blocked = choice.Blocked;
                var count = System.Threading.Interlocked.Increment(ref done);
                progress?.Invoke($"最新版を確認中… {count} / {registry.Count}");
            })).ConfigureAwait(false);
        }

        report.Packages = report.Packages
            .OrderByDescending(package => package.Outdated)
            .ThenBy(package => package.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return report;
    }

    /// <summary>
    /// 選んだプラグインを最新版にする。互換ゲートを通すため <c>dsh plugin add</c> 経由で入れる
    /// （<c>pnpm update --latest</c> は engines / peerDependencies の検査を飛ばす）。
    /// </summary>
    public static async Task<(bool Ok, string Message)> UpdateAsync(Machine machine, IReadOnlyList<PluginEntry> picks, Action<string>? progress = null)
    {
        if (picks.Count == 0)
        {
            return (true, "更新するものはありません。");
        }

        var failures = new List<string>();
        foreach (var pick in picks)
        {
            var version = pick.Latest;
            if (version is null)
            {
                failures.Add($"{pick.Name}: 最新版を確認できませんでした");
                continue;
            }

            progress?.Invoke($"{pick.Name} を {version} に更新中…");
            var spec = $"{pick.Name}@{version}";
            var (exit, output) = await RunDshAsync(machine, new[] { "plugin", "--profile", machine.Profile, "add", spec });  // ponytail: 1 件ずつ順に実行する。並列にすると package.json の書き込みが衝突する
            if (exit != 0)
            {
                failures.Add($"{pick.Name}: {Tail(output, 4)}");
            }
        }

        foreach (var name in picks.Select(pick => pick.Name))
        {
            lock (Gate)
            {
                // Cache keys are per runtime version; drop every key of this package.
                foreach (var key in LatestCache.Keys.Where(key => key.StartsWith(name + "\n", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    LatestCache.Remove(key);
                }
            }
        }

        return failures.Count == 0
            ? (true, $"{picks.Count} 件を更新しました。反映には DSH の再起動が必要です。")
            : (false, string.Join("\n", failures) + Hint(string.Join("\n", failures)));
    }

    /// <summary>
    /// pnpm はストア全体の操作ロックを取るので、別の pnpm が走っていると失敗する。
    /// 生の <c>EBUSY</c> / <c>os error 5</c> だけでは何をすればいいのか分からないため言い換える。
    /// </summary>
    private static string Hint(string output)
    {
        var locked = output.Contains("all-stores.lock", StringComparison.Ordinal)
            || output.Contains("os error 5", StringComparison.Ordinal)
            || output.Contains("EBUSY", StringComparison.Ordinal)
            || output.Contains("EPERM", StringComparison.Ordinal)
            || output.Contains("resource busy", StringComparison.Ordinal);
        return locked
            ? "\n\npnpm のストア操作ロックで止まりました。数秒おいてもう一度試し、それでも駄目なら DSH を停止してから更新してください。"
            : string.Empty;
    }

    /// <summary>registry の <c>latest</c> タグ。取得できなければ null。</summary>
    private static async Task<string?> PublishedLatestAsync(string name)
    {
        string? version = null;
        try
        {
            // scoped パッケージの / はそのままだとレジストリ側で弾かれるので %2f にする。
            var url = $"https://registry.npmjs.org/-/package/{name.Replace("/", "%2f", StringComparison.Ordinal)}/dist-tags";
            using var response = await Http.GetAsync(url).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (document.RootElement.TryGetProperty("latest", out var latest))
                {
                    version = latest.GetString();
                }
            }
        }
        catch
        {
            // 最新版は取れなくても一覧は出す（ピン留めと同じ表示になる）。
        }
        return version;
    }

    /// <summary>
    /// The version to offer: the newest published version the machine's DSH satisfies, because
    /// <c>dsh plugin add</c> rejects a plugin whose <c>engines.dsh</c> / dsh peer needs a newer DSH.
    /// When the tag's latest is incompatible, walk the published versions back to the newest one the
    /// gate accepts. An unknown runtime keeps the old behaviour (raw latest; the gate has the last word).
    /// </summary>
    private static async Task<LatestChoice> LatestAsync(string name, string? runtime)
    {
        var key = name + "\n" + (runtime ?? "");
        lock (Gate)
        {
            if (LatestCache.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < LatestTtl)
            {
                return cached.Choice;
            }
        }

        var choice = await FetchLatestAsync(name, runtime).ConfigureAwait(false);
        lock (Gate)
        {
            LatestCache[key] = (choice, DateTime.UtcNow);
        }
        return choice;
    }

    private static async Task<LatestChoice> FetchLatestAsync(string name, string? runtime)
    {
        var published = await PublishedLatestAsync(name).ConfigureAwait(false);
        if (published is null) return new LatestChoice(null, null, null);
        if (runtime is null) return new LatestChoice(published, published, null);

        var requirements = await RequirementsAsync(name, published).ConfigureAwait(false);
        if (requirements is null || Satisfies(runtime, requirements))
        {
            // The manifest could not be read: offer the raw latest and leave the check to the gate.
            return new LatestChoice(published, published, null);
        }

        var compatible = await NewestCompatibleAsync(name, published, runtime).ConfigureAwait(false);
        return new LatestChoice(compatible, published, Describe(requirements));
    }

    /// <summary>The ranges the plugin gate checks: <c>engines.dsh</c> alone when present, else the dsh peers.</summary>
    private static async Task<List<(string Field, string Range)>?> RequirementsAsync(string name, string version)
    {
        try
        {
            var url = $"https://registry.npmjs.org/{name.Replace("/", "%2f", StringComparison.Ordinal)}/{Uri.EscapeDataString(version)}";
            using var response = await Http.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            return RequirementsOf(document.RootElement);
        }
        catch
        {
            return null;
        }
    }

    private static List<(string Field, string Range)> RequirementsOf(JsonElement manifest)
    {
        var requirements = new List<(string Field, string Range)>();
        if (manifest.TryGetProperty("engines", out var engines) && engines.ValueKind == JsonValueKind.Object &&
            engines.TryGetProperty("dsh", out var engineRange) && engineRange.ValueKind == JsonValueKind.String &&
            engineRange.GetString()?.Trim() is { Length: > 0 } engineText)
        {
            requirements.Add(("engines.dsh", engineText));
            return requirements;
        }

        if (manifest.TryGetProperty("peerDependencies", out var peers) && peers.ValueKind == JsonValueKind.Object)
        {
            foreach (var peer in peers.EnumerateObject())
            {
                if (peer.Name != "@deepseek-ai/dsh" && !peer.Name.StartsWith("@deepseek-ai/dsh-", StringComparison.Ordinal)) continue;
                if (peer.Value.ValueKind != JsonValueKind.String) continue;
                if (peer.Value.GetString()?.Trim() is { Length: > 0 } range) requirements.Add((peer.Name, range));
            }
        }
        return requirements;
    }

    private static bool Satisfies(string runtime, List<(string Field, string Range)> requirements)
    {
        foreach (var (_, range) in requirements)
        {
            // The gate treats a workspace link as "this runtime" (it is the local-dev spelling).
            if (range.StartsWith("workspace:", StringComparison.OrdinalIgnoreCase)) continue;
            if (!DshUpdates.Satisfies(runtime, range)) return false;
        }
        return true;
    }

    private static string Describe(List<(string Field, string Range)> requirements) =>
        string.Join("、", requirements.Select(requirement => $"DSH {requirement.Range}"));

    /// <summary>
    /// Walks published versions back to the newest one the runtime satisfies. Uses the abbreviated
    /// packument (one request, engines / peerDependencies per version); only this fallback path fetches
    /// it because a few packages publish ~12k versions (16 MB) and that would stall the page. Over the
    /// size cap the answer is "no compatible version", which the UI states as such.
    /// </summary>
    private static async Task<string?> NewestCompatibleAsync(string name, string published, string runtime)
    {
        const int MaxDocumentChars = 4_000_000;
        try
        {
            var url = $"https://registry.npmjs.org/{name.Replace("/", "%2f", StringComparison.Ordinal)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.npm.install-v1+json");
            using var response = await Http.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            if (response.Content.Headers.ContentLength is { } length && length > MaxDocumentChars) return null;
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (body.Length > MaxDocumentChars) return null;

            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("versions", out var versions) || versions.ValueKind != JsonValueKind.Object) return null;

            string? best = null;
            foreach (var version in versions.EnumerateObject())
            {
                if (!DshUpdates.IsVersion(version.Name)) continue;
                // Never offer a version newer than the dist-tag latest (a stray prerelease).
                if (DshUpdates.Compare(version.Name, published) > 0) continue;
                if (!Satisfies(runtime, RequirementsOf(version.Value))) continue;
                if (best is null || DshUpdates.Compare(version.Name, best) > 0) best = version.Name;
            }
            return best;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The DSH version the plugin gate runs against on that machine; null when unknown.</summary>
    private static async Task<string?> RuntimeVersionAsync(Machine machine)
    {
        try
        {
            if (machine.Kind == MachineKind.Local) return await Task.Run(() => DshUpdates.LocalVersion()).ConfigureAwait(false);
            var (exit, output) = await RunDshAsync(machine, new[] { "--version" }).ConfigureAwait(false);
            return exit == 0 ? VersionToken(output) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? VersionToken(string output)
    {
        foreach (var raw in output.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var value = raw.TrimStart('v', 'V');
            if (value.Length >= 5 && char.IsDigit(value[0]) && value.Count(character => character == '.') >= 2)
            {
                return value;
            }
        }
        return null;
    }

    private sealed class LatestChoice
    {
        public LatestChoice(string? version, string? published, string? blocked)
        {
            Version = version;
            Published = published;
            Blocked = blocked;
        }

        /// <summary>Installable version (the newest one compatible with the runtime).</summary>
        public string? Version { get; }
        /// <summary>The registry's <c>latest</c> tag, for the "互換版" explanation.</summary>
        public string? Published { get; }
        /// <summary>Why <see cref="Published"/> is not offered (e.g. <c>DSH &gt;=0.3.0-alpha.1</c>).</summary>
        public string? Blocked { get; }
    }

    private static async Task<PluginReport> ProbeAsync(Machine machine)
    {
        var script = ProbeScript(machine.Profile);
        int exit;
        string output;

        if (machine.Kind == MachineKind.Local)
        {
            (exit, output) = await Task.Run(() => RunNodeLocal(script)).ConfigureAwait(false);
        }
        else
        {
            var alias = machine.SshAlias ?? machine.Name;
            var command = machine.Platform == "windows" ? "cmd /d /c node" : "node";
            var (code, stdout, stderr) = await Ssh.RunAsync(alias, command, 30, script).ConfigureAwait(false);
            exit = code;
            output = stdout + stderr;
        }

        if (exit != 0)
        {
            return new PluginReport
            {
                Profile = machine.Profile,
                Error = $"プラグインの一覧を読めませんでした: {Tail(output, 4)}",
            };
        }

        try
        {
            var result = JsonSerializer.Deserialize<ProbeResult>(output, ProbeJson);
            if (result is null)
            {
                return new PluginReport { Profile = machine.Profile, Error = "プラグインの一覧が空でした" };
            }

            return new PluginReport
            {
                Profile = string.IsNullOrEmpty(result.Profile) ? machine.Profile : result.Profile!,
                Directory = result.Dir,
                Error = result.Error,
                Packages = result.Packages
                    .Select(item => new PluginEntry { Name = item.Name, Spec = item.Spec, Version = string.IsNullOrEmpty(item.Version) ? null : item.Version })
                    .ToList(),
            };
        }
        catch (JsonException error)
        {
            return new PluginReport { Profile = machine.Profile, Error = $"プラグインの一覧を解釈できませんでした: {error.Message}" };
        }
    }

    /// <summary>
    /// プロファイルの package.json と node_modules の実版を 1 回の node 実行で集める。
    /// 引用符を持ち込まないため、文字列はすべて単一引用符で書く。
    /// </summary>
    private static string ProbeScript(string profile)
    {
        var literal = "'" + profile.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
        return $$"""
            const fs = require('fs'), path = require('path'), os = require('os');
            const profile = {{literal}};
            const out = { profile: profile, dir: null, error: null, packages: [] };
            try {
              const dir = path.join(os.homedir(), '.dsh', 'profiles', profile);
              out.dir = dir;
              const pkg = JSON.parse(fs.readFileSync(path.join(dir, 'package.json'), 'utf8'));
              const deps = (pkg && pkg.dependencies) || {};
              const names = Object.keys(deps).sort();
              for (let i = 0; i < names.length; i++) {
                const name = names[i];
                let version = null;
                try {
                  version = JSON.parse(fs.readFileSync(path.join(dir, 'node_modules', name, 'package.json'), 'utf8')).version || null;
                } catch (e) { }
                out.packages.push({ name: name, spec: String(deps[name]), version: version });
              }
            } catch (e) {
              out.error = String((e && e.message) || e);
            }
            process.stdout.write(JSON.stringify(out));
            """;
    }

    private static (int Exit, string Output) RunNodeLocal(string script)
    {
        try
        {
            var info = new ProcessStartInfo("node")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                // pnpm and node write UTF-8; without this the Japanese messages of a
                // failed install come back as mojibake.
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            info.ArgumentList.Add("-e");
            info.ArgumentList.Add(script);

            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, "node を起動できませんでした");
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                try { process.Kill(true); } catch { }
                return (-2, "node が 30 秒で応答しませんでした");
            }

            return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }
        catch (Exception error)
        {
            return (-1, error.Message);
        }
    }

    /// <summary>そのマシンで <c>dsh plugin …</c> を実行する。</summary>
    private static async Task<(int Exit, string Output)> RunDshAsync(Machine machine, string[] arguments)
    {
        if (machine.Kind == MachineKind.Local)
        {
            var line = Quote(Local.DshCommand()) + " " + string.Join(" ", arguments.Select(Quote));
            return await Task.Run(() => RunCaptured("cmd", new[] { "/d", "/c", line }, 300_000)).ConfigureAwait(false);
        }

        var alias = machine.SshAlias ?? machine.Name;
        var args = string.Join(" ", arguments.Select(argument => $"'{argument.Replace("'", "'\\''")}'"));
        if (machine.Platform == "windows")
        {
            var script = string.Join("\n", new[]
            {
                "$ErrorActionPreference = 'Continue'",
                "$dsh = Join-Path $env:APPDATA 'npm\\dsh.cmd'",
                "if (-not (Test-Path $dsh)) { $dsh = 'dsh' }",
                $"& $dsh {args}",
                "exit $LASTEXITCODE",
            });
            var (exit, stdout, stderr) = await Ssh.RunPowerShellAsync(alias, script, 300).ConfigureAwait(false);
            return (exit, stdout + stderr);
        }

        var posix = string.Join("\n", new[]
        {
            Ssh.PosixPath,
            "d=$(command -v dsh) || { echo 'dsh not found on this machine (check the remote PATH)' >&2; exit 127; }",
            $"\"$d\" {args}",
            "exit $?",
        });
        var (code, outText, errText) = await Ssh.RunAsync(alias, "sh", 300, posix).ConfigureAwait(false);
        return (code, outText + errText);
    }

    private static (int Exit, string Output) RunCaptured(string file, string[] arguments, int timeoutMs)
    {
        try
        {
            var info = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, $"{file} を起動できませんでした");
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { }
                return (-2, $"{timeoutMs / 1000} 秒で応答しませんでした");
            }

            return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }
        catch (Exception error)
        {
            return (-1, error.Message);
        }
    }

    /// <summary>cmd.exe の引数用に引用する（空白や記号を含むパス対策）。</summary>
    private static string Quote(string value) =>
        value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '&', '(', ')', '^' }) < 0 ? value : $"\"{value}\"";

    private static string Tail(string text, int lines)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return "(出力なし)";
        }

        var split = trimmed.Split('\n');
        return split.Length <= lines ? trimmed : string.Join("\n", split.Skip(split.Length - lines)).Trim();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("dshl-plugin-check");
        return client;
    }

    private sealed class ProbeResult
    {
        public string? Profile { get; set; }
        public string? Dir { get; set; }
        public string? Error { get; set; }
        public List<ProbePackage> Packages { get; set; } = new();
    }

    private sealed class ProbePackage
    {
        public string Name { get; set; } = "";
        public string Spec { get; set; } = "";
        public string? Version { get; set; }
    }
}
