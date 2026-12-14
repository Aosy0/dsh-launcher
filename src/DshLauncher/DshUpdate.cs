using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace DshLauncher;

internal sealed class DshVersionInfo
{
    /// <summary>Version of the DSH that the local machine runs; null when it cannot be read.</summary>
    public string? Current { get; init; }

    /// <summary>Newest published version across the registry's dist-tags; null when the check failed.</summary>
    public string? Target { get; init; }

    /// <summary>dist-tag carrying <see cref="Target"/> (`latest` / `next` / `alpha` …); null when unknown.</summary>
    public string? Channel { get; init; }

    /// <summary>All published dist-tags by name; empty when the check failed.</summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();

    public bool IsNewer { get; init; }

    public string? Error { get; init; }
}

/// <summary>
/// DSH itself (the `@deepseek-ai/dsh` npm package), not the launcher exe: the launcher reads the
/// installed version (locally from the package next to the dsh shim, on SSH machines through
/// `dsh --version`), compares it with every published dist-tag (`latest`, `next`, `alpha`, …) and
/// picks the newest one — pre-release channels included. Updates stop that machine's DSH (locally
/// or through the remote helper over SSH), run `npm install -g` into the same npm prefix, and start
/// it again when it was running before.
/// </summary>
internal static class DshUpdates
{
    public const string Package = "@deepseek-ai/dsh";

    /// <summary>How long an installed version stays cached in memory.</summary>
    private static readonly TimeSpan VersionCache = TimeSpan.FromMinutes(5);

    private static readonly HttpClient Http = CreateClient();
    private static readonly object Gate = new();

    private static string? _version;
    private static DateTime _checkedAt = DateTime.MinValue;

    public static string DistTagsUrl => $"https://registry.npmjs.org/-/package/{Package}/dist-tags";

    /// <summary>Last version read by <see cref="LocalVersion"/>; null until the first read.</summary>
    public static string? CachedVersion
    {
        get { lock (Gate) return _version; }
    }

    /// <summary>The version of the dsh the launcher starts, cached for a few minutes.</summary>
    public static string? LocalVersion(bool refresh = false)
    {
        lock (Gate)
        {
            if (!refresh && _version is not null && (DateTime.UtcNow - _checkedAt) < VersionCache) return _version;
            _version = ReadInstalledVersion();
            _checkedAt = DateTime.UtcNow;
            return _version;
        }
    }

    private static string? ReadInstalledVersion()
    {
        var shim = Local.DshCommand();

        // The npm shim sits next to node_modules, so the package metadata is authoritative and
        // avoids spawning node (about a second) on every refresh.
        if (Path.IsPathRooted(shim))
        {
            var directory = Path.GetDirectoryName(shim);
            if (directory is not null)
            {
                var package = Path.Combine(directory, "node_modules", "@deepseek-ai", "dsh", "package.json");
                var fromDisk = ReadPackageVersion(package);
                if (fromDisk is not null) return fromDisk;
            }
        }

        return QueryVersion(shim);
    }

    private static string? ReadPackageVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty("version", out var version) ? version.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Fallback for a dsh that is only reachable through PATH.</summary>
    private static string? QueryVersion(string shim)
    {
        var (exit, output) = RunCapture("cmd.exe", $"/d /c \"\"{shim}\" --version\"", 20_000);
        if (exit != 0) return null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0 && (char.IsDigit(line[0]) || line[0] is 'v' or 'V')) return line.TrimStart('v', 'V');
        }
        return null;
    }

    /// <summary>Every published dist-tag (`latest` / `next` / `alpha` …), or null when unreachable.</summary>
    public static async Task<IReadOnlyDictionary<string, string>?> DistTagsAsync()
    {
#if DEBUG
        // Laboratory seams (debug builds only): tags can be scripted without publishing anything.
        var scripted = Environment.GetEnvironmentVariable("DSHL_DSH_TAGS");
        if (!string.IsNullOrWhiteSpace(scripted)) return ParseScriptedTags(scripted);
        var single = Environment.GetEnvironmentVariable("DSHL_DSH_LATEST");
        if (!string.IsNullOrWhiteSpace(single))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["latest"] = single.Trim() };
        }
#endif
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, DistTagsUrl);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString() is { Length: > 0 } version)
                {
                    tags[property.Name] = version.Trim();
                }
            }
            return tags.Count == 0 ? null : tags;
        }
        catch
        {
            return null;
        }
    }

#if DEBUG
    private static IReadOnlyDictionary<string, string> ParseScriptedTags(string scripted)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in scripted.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2 && pair[0].Length > 0 && pair[1].Length > 0) tags[pair[0]] = pair[1];
        }
        return tags.Count == 0
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["latest"] = scripted.Trim() }
            : tags;
    }
#endif

    /// <summary>
    /// Newest version across the tags (pre-release channels included) and the tag that carries it.
    /// Equal versions keep the earliest tag, preferring `latest` so a stable release never loses to a
    /// channel that merely repeats it.
    /// </summary>
    public static (string Version, string Channel)? SelectTarget(IReadOnlyDictionary<string, string> tags)
    {
        (string Version, string Channel)? best = null;
        foreach (var (channel, version) in tags)
        {
            if (string.IsNullOrWhiteSpace(version)) continue;
            if (best is null)
            {
                best = (version, channel);
                continue;
            }
            var compared = Compare(version, best.Value.Version);
            if (compared > 0 || (compared == 0 && PreferChannel(channel, best.Value.Channel)))
            {
                best = (version, channel);
            }
        }
        return best;
    }

    private static bool PreferChannel(string candidate, string current) =>
        candidate.Equals("latest", StringComparison.OrdinalIgnoreCase) &&
        !current.Equals("latest", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the version carries a pre-release suffix (`0.2.2-rc.3`).</summary>
    public static bool IsPrerelease(string? version) =>
        version is not null && version.Contains('-', StringComparison.Ordinal);

    /// <summary>Installed and newest published versions together, with the comparison and an error.</summary>
    public static async Task<DshVersionInfo> CheckAsync()
    {
        var current = await Task.Run(() => LocalVersion());
        return await CompareAsync(current).ConfigureAwait(false);
    }

    /// <summary>Same check against the DSH installed on any machine (SSH runs `dsh --version` there).</summary>
    public static async Task<DshVersionInfo> CheckAsync(Machine machine)
    {
        var current = await VersionAsync(machine).ConfigureAwait(false);
        return await CompareAsync(current).ConfigureAwait(false);
    }

    /// <summary>The DSH version installed on that machine; null when it cannot be read.</summary>
    public static async Task<string?> VersionAsync(Machine machine)
    {
        try
        {
            if (machine.Kind == MachineKind.Local) return await Task.Run(() => LocalVersion()).ConfigureAwait(false);
            var (exit, output) = await RunDshAsync(machine, new[] { "--version" }).ConfigureAwait(false);
            return exit == 0 ? VersionToken(output) : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<DshVersionInfo> CompareAsync(string? current)
    {
        var tags = await DistTagsAsync();
        var target = tags is null ? null : SelectTarget(tags);
        var newer = current is not null && target is not null && Compare(target.Value.Version, current) > 0;
        var error = current is null
            ? "インストール済みの DSH バージョンを確認できませんでした。"
            : tags is null
                ? "最新バージョンを確認できませんでした（npm レジストリに接続できません）。"
                : target is null
                    ? "npm レジストリに公開されているバージョンがありません。"
                    : null;
        return new DshVersionInfo
        {
            Current = current,
            Target = target?.Version,
            Channel = target?.Channel,
            Tags = tags ?? new Dictionary<string, string>(),
            IsNewer = newer,
            Error = error,
        };
    }

    /// <summary>The npm executable used for the global install.</summary>
    public static string NpmPath()
    {
#if DEBUG
        // Laboratory seam (debug builds only): a stub npm lets tests exercise stop/install/start.
        var overridden = Environment.GetEnvironmentVariable("DSHL_DSH_NPM");
        if (!string.IsNullOrWhiteSpace(overridden)) return overridden.Trim();
#endif
        var candidates = new[]
        {
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? "", "nodejs", "npm.cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "npm.cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "npm.cmd"),
        };
        foreach (var candidate in candidates)
        {
            if (candidate.Length > 0 && File.Exists(candidate)) return candidate;
        }

        var (exit, output) = RunCapture("cmd.exe", "/d /c \"where npm\"", 10_000);
        if (exit == 0)
        {
            var found = output.Split('\n')
                .Select(line => line.Trim())
                .FirstOrDefault(line => line.EndsWith("npm.cmd", StringComparison.OrdinalIgnoreCase));
            if (found is not null && File.Exists(found)) return found;
        }
        return "npm";
    }

    /// <summary>Human-readable install command, used in confirmation receipts and CLI plans.</summary>
    public static string InstallCommandLine(string version) => $"npm install -g {Package}@{version}";

    /// <summary>Local update log; the npm transcript goes here for troubleshooting.</summary>
    public static string LogPath
    {
        get
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DshLauncher", "logs");
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, "dsh-update.log");
        }
    }

    /// <summary>
    /// Stops the local DSH when it is running, installs the exact version (pinned, so the result is
    /// reproducible), verifies it, and starts DSH again when it was running before. Failures restart
    /// the previous version so the machine is never left stopped without a reason in the message.
    /// </summary>
    public static async Task<(bool Ok, string Message)> InstallAsync(
        Machine machine, string version, Action<string>? progress = null)
    {
        if (machine.Kind != MachineKind.Local)
            return await InstallRemoteAsync(machine, version, progress).ConfigureAwait(false);

        var wasRunning = Ports.ListenerPid(machine.Port) is not null;
        if (wasRunning)
        {
            progress?.Invoke("停止しています");
            var stop = await Local.StopAsync(machine);
            if (!stop.Ok)
            {
                return (false, $"停止に失敗したため更新しませんでした（{stop.Message}）。");
            }
        }

        progress?.Invoke($"{version} をインストールしています");
        var npm = NpmPath();
        var spec = $"{Package}@{version}";
        var arguments = NpmArguments(npm, $"install -g {spec}");
        AppendLog($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {InstallCommandLine(version)} (npm: {npm})");
        var (exit, output) = await Task.Run(() => RunCapture("cmd.exe", arguments, 600_000));
        AppendLog(output.TrimEnd());
        AppendLog($"=== exit {exit}");

        if (exit != 0)
        {
            if (wasRunning) await Local.StartAsync(machine);
            var tail = Tail(output, 6);
            var detail = tail.Length == 0 ? "" : "\n" + tail;
            return (false,
                $"npm install に失敗しました（終了コード {exit}）。{(wasRunning ? "元のバージョンで起動し直しました。" : "")}{detail}");
        }

        var installed = LocalVersion(refresh: true);
        if (wasRunning)
        {
            progress?.Invoke("起動しています");
            var start = await Local.StartAsync(machine);
            if (!start.Ok)
            {
                return (false, $"DSH {installed ?? version} に更新しましたが、起動に失敗しました（{start.Message}）。");
            }
        }

        if (installed is null)
        {
            return (true, $"DSH {version} に更新しました（バージョンは確認できませんでした）。");
        }
        if (!VersionEquals(installed, version))
        {
            return (false,
                $"npm install は成功しましたが、dsh --version は {installed} のままです。" +
                $"別の場所の dsh が優先されている可能性があります（{InstallCommandLine(version)}）。");
        }
        return (true, $"DSH {installed} に更新しました。{(wasRunning ? "起動し直しています。" : "")}");
    }

    /// <summary>Remote update: same stop → install → verify → start through SSH and the remote helper.</summary>
    private static async Task<(bool Ok, string Message)> InstallRemoteAsync(
        Machine machine, string version, Action<string>? progress)
    {
        var status = await Remote.ActionAsync(machine, "status").ConfigureAwait(false);
        if (!status.Ok)
            return (false, $"状態を確認できませんでした（{status.Message}）。");

        var wasRunning = status.Message == "running";
        if (wasRunning)
        {
            progress?.Invoke("停止しています");
            var stop = await Remote.ActionAsync(machine, "stop").ConfigureAwait(false);
            if (!stop.Ok)
                return (false, $"停止に失敗したため更新しませんでした（{stop.Message}）。");
        }

        progress?.Invoke($"{version} をインストールしています");
        var alias = machine.SshAlias ?? machine.Name;
        AppendLog($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {InstallCommandLine(version)} ({machine.Id}, remote {alias})");
        var (exit, output) = await RemoteNpmInstallAsync(machine, version).ConfigureAwait(false);
        AppendLog(output.TrimEnd());
        AppendLog($"=== exit {exit}");

        if (exit != 0)
        {
            if (wasRunning) await Remote.ActionAsync(machine, "start").ConfigureAwait(false);
            var tail = Tail(output, 6);
            var detail = tail.Length == 0 ? "" : "\n" + tail;
            return (false,
                $"npm install に失敗しました（終了コード {exit}）。{(wasRunning ? "元のバージョンで起動し直しました。" : "")}{detail}");
        }

        var installed = await VersionAsync(machine).ConfigureAwait(false);
        if (wasRunning)
        {
            progress?.Invoke("起動しています");
            var start = await Remote.ActionAsync(machine, "start").ConfigureAwait(false);
            if (!start.Ok)
            {
                return (false, $"DSH {installed ?? version} に更新しましたが、起動に失敗しました（{start.Message}）。");
            }
        }

        if (installed is null)
        {
            return (true, $"DSH {version} に更新しました（バージョンは確認できませんでした）。");
        }
        if (!VersionEquals(installed, version))
        {
            return (false,
                $"npm install は成功しましたが、dsh --version は {installed} のままです。" +
                $"別の場所の dsh が優先されている可能性があります（{InstallCommandLine(version)}）。");
        }
        return (true, $"DSH {installed} に更新しました。{(wasRunning ? "起動し直しています。" : "")}");
    }

    /// <summary>
    /// Runs `npm install -g @deepseek-ai/dsh@&lt;version&gt;` on a remote machine. POSIX hosts install
    /// into the npm prefix the resolved `dsh` already lives in, so an older copy elsewhere cannot
    /// keep shadowing the new one.
    /// </summary>
    private static async Task<(int Exit, string Output)> RemoteNpmInstallAsync(Machine machine, string version)
    {
        var alias = machine.SshAlias ?? machine.Name;
        var spec = $"{Package}@{version}";
        if (machine.Platform == "windows")
        {
            var quoted = "'" + spec.Replace("'", "''") + "'";
            var script = string.Join("\n", new[]
            {
                "$ErrorActionPreference = 'Continue'",
                "$npm = Get-Command npm.cmd -ErrorAction SilentlyContinue",
                "if (-not $npm) { $npm = Get-Command npm -ErrorAction SilentlyContinue }",
                "if (-not $npm) { Write-Output 'npm not found on this machine'; exit 127 }",
                $"& $npm.Source install -g {quoted} 2>&1 | ForEach-Object {{ $_.ToString() }}",
                "exit $LASTEXITCODE",
            });
            var (exit, stdout, stderr) = await Ssh.RunPowerShellAsync(alias, script, 600).ConfigureAwait(false);
            return (exit, stdout + stderr);
        }

        var posix = string.Join("\n", new[]
        {
            Ssh.PosixPath,
            "d=$(command -v dsh) || { echo 'dsh not found on this machine (check the remote PATH)' >&2; exit 127; }",
            "prefix=$(cd \"$(dirname \"$d\")/..\" 2>/dev/null && pwd)",
            "if [ -n \"$prefix\" ] && [ -w \"$prefix\" ]; then set -- --prefix \"$prefix\"; fi",
            $"npm install -g \"$@\" '{spec.Replace("'", "'\\''")}' 2>&1",
        });
        var (code, outText, errText) = await Ssh.RunAsync(alias, "sh", 600, posix).ConfigureAwait(false);
        return (code, outText + errText);
    }

    private static string NpmArguments(string npm, string rest)
    {
        // cmd.exe needs the executable quoted inside the /c command string; a bare name is left alone
        // so that PATH resolution keeps working.
        return Path.IsPathRooted(npm) || npm.Contains(' ')
            ? $"/d /c \"\"{npm}\" {rest}\""
            : $"/d /c \"{npm} {rest}\"";
    }

    /// <summary>そのマシンで <c>dsh …</c> を実行する（ローカルは cmd、リモートは SSH）。</summary>
    public static async Task<(int Exit, string Output)> RunDshAsync(Machine machine, string[] arguments)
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
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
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

    private static (int Exit, string Output) RunCapture(string file, string arguments, int timeoutMs)
    {
        try
        {
            var psi = new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using var process = Process.Start(psi);
            if (process is null) return (-1, "failed to start " + file);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { /* already gone */ }
                return (-2, $"timeout after {timeoutMs / 1000}s");
            }
            process.WaitForExit();
            return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }
        catch (Exception error)
        {
            return (-1, error.Message);
        }
    }

    private static void AppendLog(string text)
    {
        try
        {
            File.AppendAllText(LogPath, text + Environment.NewLine, new UTF8Encoding(false));
        }
        catch
        {
            // The transcript is a diagnostic aid; an unwritable log never blocks the update.
        }
    }

    private static string Tail(string text, int lines)
    {
        var all = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (all.Length == 0) return "";
        return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines)).Select(line => line.TrimEnd()));
    }

    /// <summary>Semver comparison (prerelease ordering included): positive when <paramref name="left"/> is newer.</summary>
    public static int Compare(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return 0;
        var a = SplitVersion(left);
        var b = SplitVersion(right);
        var core = CompareCore(a.Core, b.Core);
        if (core != 0) return core;
        if (a.Pre.Length == 0 && b.Pre.Length == 0) return 0;
        if (a.Pre.Length == 0) return 1;
        if (b.Pre.Length == 0) return -1;
        return ComparePrerelease(a.Pre, b.Pre);
    }

    public static bool VersionEquals(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && Compare(left, right) == 0;

    private static (int[] Core, string[] Pre) SplitVersion(string text)
    {
        var value = text.Trim().TrimStart('v', 'V');
        var plus = value.IndexOf('+');
        if (plus >= 0) value = value[..plus];
        var dash = value.IndexOf('-');
        var coreText = dash >= 0 ? value[..dash] : value;
        var preText = dash >= 0 ? value[(dash + 1)..] : "";
        var core = coreText.Split('.')
            .Select(part => int.TryParse(part, out var number) ? number : 0)
            .ToArray();
        var pre = preText.Length == 0 ? Array.Empty<string>() : preText.Split('.');
        return (core, pre);
    }

    private static int CompareCore(int[] left, int[] right)
    {
        var length = Math.Max(left.Length, right.Length);
        for (var i = 0; i < length; i++)
        {
            var a = i < left.Length ? left[i] : 0;
            var b = i < right.Length ? right[i] : 0;
            if (a != b) return a.CompareTo(b);
        }
        return 0;
    }

    private static int ComparePrerelease(string[] left, string[] right)
    {
        var length = Math.Max(left.Length, right.Length);
        for (var i = 0; i < length; i++)
        {
            if (i >= left.Length) return -1;
            if (i >= right.Length) return 1;
            var hasNumber = int.TryParse(left[i], out var a);
            var hasOtherNumber = int.TryParse(right[i], out var b);
            if (hasNumber && hasOtherNumber)
            {
                if (a != b) return a.CompareTo(b);
            }
            else if (hasNumber)
            {
                return -1;
            }
            else if (hasOtherNumber)
            {
                return 1;
            }
            else
            {
                var compared = string.CompareOrdinal(left[i], right[i]);
                if (compared != 0) return compared;
            }
        }
        return 0;
    }

    /// <summary>True when <paramref name="version"/> is a full semantic version (build metadata allowed).</summary>
    public static bool IsVersion(string? version) =>
        !string.IsNullOrWhiteSpace(version) && TryParsePartial(version.Trim(), out var parsed)
        && parsed.Major is not null && parsed.Minor is not null && parsed.Patch is not null;

    /// <summary>
    /// True when <paramref name="version"/> satisfies an npm semver range, mirroring the plugin gate
    /// (node-semver <c>satisfies(version, range, { includePrerelease: true })</c>). An empty range is
    /// rejected, the same way the gate does. The gate checks <c>engines.dsh</c> / the
    /// <c>@deepseek-ai/dsh</c> peers of a plugin manifest, so only the common range forms matter here:
    /// comparators, <c>^</c> / <c>~</c>, x-ranges, hyphen ranges and <c>||</c>.
    /// </summary>
    public static bool Satisfies(string? version, string? range)
    {
        if (!IsVersion(version) || string.IsNullOrWhiteSpace(range)) return false;
        var value = version!.Trim();
        foreach (var alternative in range.Split("||", StringSplitOptions.None))
        {
            if (SatisfiesSet(value, alternative)) return true;
        }
        return false;
    }

    private static bool SatisfiesSet(string version, string set)
    {
        var text = NormalizeSpacing(set.Trim());
        if (text.Length == 0) return true; // an empty alternative is `*`; a wholly empty range was rejected above

        var hyphen = text.IndexOf(" - ", StringComparison.Ordinal);
        if (hyphen > 0)
        {
            var low = text[..hyphen].Trim();
            var high = text[(hyphen + 3)..].Trim();
            if (low.IndexOf(' ') < 0 && high.IndexOf(' ') < 0) return HyphenSatisfied(version, low, high);
        }

        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TokenSatisfied(version, token)) return false;
        }
        return true;
    }

    /// <summary>Removes the spaces node-semver allows between an operator and its version (<c>&gt;= 1.2.3</c>).</summary>
    private static string NormalizeSpacing(string text)
    {
        text = text.Replace("~>", "~", StringComparison.Ordinal);
        foreach (var op in new[] { ">=", "<=", ">", "<", "=", "~", "^" })
        {
            text = text.Replace(op + " ", op, StringComparison.Ordinal);
        }
        return text;
    }

    private static bool TokenSatisfied(string version, string token)
    {
        var op = "";
        foreach (var candidate in new[] { ">=", "<=", ">", "<", "=", "^", "~" })
        {
            if (!token.StartsWith(candidate, StringComparison.Ordinal)) continue;
            op = candidate;
            token = token[candidate.Length..];
            break;
        }

        if (!TryParsePartial(token, out var partial)) return false;
        if (partial.Major is null) return op is "" or "=" or ">=" or "<=" or "^" or "~"; // `*` matches anything
        var fill = Fill(partial);

        switch (op)
        {
            case "":
            case "=":
                if (partial.Minor is null) return AtLeast(version, Floor(partial)) && Below(version, $"{partial.Major + 1}.0.0-0");
                if (partial.Patch is null) return AtLeast(version, Floor(partial)) && Below(version, $"{partial.Major}.{partial.Minor + 1}.0-0");
                return Compare(version, fill) == 0;
            case ">=":
                return AtLeast(version, Floor(partial));
            case ">":
                if (partial.Minor is null) return AtLeast(version, $"{partial.Major + 1}.0.0-0");
                if (partial.Patch is null) return AtLeast(version, $"{partial.Major}.{partial.Minor + 1}.0-0");
                return Compare(version, fill) > 0;
            case "<":
                if (partial.Minor is null) return Below(version, $"{partial.Major}.0.0-0");
                if (partial.Patch is null) return Below(version, $"{partial.Major}.{partial.Minor}.0-0");
                return Compare(version, fill) < 0;
            case "<=":
                if (partial.Minor is null) return Below(version, $"{partial.Major + 1}.0.0-0");
                if (partial.Patch is null) return Below(version, $"{partial.Major}.{partial.Minor + 1}.0-0");
                return Compare(version, fill) <= 0;
            case "^":
                return CaretSatisfied(version, partial);
            default:
                return TildeSatisfied(version, partial);
        }
    }

    private static bool CaretSatisfied(string version, Partial partial)
    {
        var major = partial.Major!.Value;
        if (major > 0) return AtLeast(version, Floor(partial)) && Below(version, $"{major + 1}.0.0-0");
        if (partial.Minor is null) return Below(version, "1.0.0-0");
        var minor = partial.Minor.Value;
        if (minor > 0) return AtLeast(version, Floor(partial)) && Below(version, $"0.{minor + 1}.0-0");
        if (partial.Patch is null) return Below(version, "0.1.0-0");
        var patch = partial.Patch.Value;
        return AtLeast(version, Floor(partial)) && (patch < int.MaxValue ? Below(version, $"0.0.{patch + 1}-0") : true);
    }

    private static bool TildeSatisfied(string version, Partial partial)
    {
        var major = partial.Major!.Value;
        if (partial.Minor is null) return AtLeast(version, Floor(partial)) && Below(version, $"{major + 1}.0.0-0");
        var minor = partial.Minor.Value;
        return AtLeast(version, Floor(partial)) && Below(version, $"{major}.{minor + 1}.0-0");
    }

    private static bool HyphenSatisfied(string version, string low, string high)
    {
        if (!TryParsePartial(low, out var from) || !TryParsePartial(high, out var to)) return false;
        if (from.Major is null || to.Major is null) return false;
        if (!AtLeast(version, HyphenFloor(from))) return false;
        if (to.Minor is null) return Below(version, $"{to.Major + 1}.0.0-0");
        if (to.Patch is null) return Below(version, $"{to.Major}.{to.Minor + 1}.0-0");
        return Compare(version, Fill(to)) <= 0;
    }

    // a hyphen range always floors its lower bound at -0 under includePrerelease,
    // so `1.2.3 - 2` accepts 1.2.3-alpha.
    private static string HyphenFloor(Partial partial) =>
        partial.Pre.Length == 0 ? Fill(partial) + "-0" : Fill(partial);
    private static bool AtLeast(string version, string bound) => Compare(version, bound) >= 0;
    private static bool Below(string version, string bound) => Compare(version, bound) < 0;

    private readonly record struct Partial(int? Major, int? Minor, int? Patch, string Pre);

    private static string Fill(Partial partial)
    {
        var text = $"{partial.Major ?? 0}.{partial.Minor ?? 0}.{partial.Patch ?? 0}";
        return partial.Pre.Length == 0 ? text : text + "-" + partial.Pre;
    }

    // node-semver adds -0 only to bounds it synthesized from a partial version
    // (^0.2 means >=0.2.0-0, >=0 means >=0.0.0-0); a fully specified version keeps its text.
    private static string Floor(Partial partial) =>
        partial.Patch is null ? Fill(partial) + "-0" : Fill(partial);

    private static bool TryParsePartial(string text, out Partial partial)
    {
        partial = new Partial(null, null, null, "");
        var value = text.Trim();
        if (value.Length == 0) return false;
        if (value[0] is 'v' or 'V') value = value[1..];
        var plus = value.IndexOf('+');
        if (plus >= 0) value = value[..plus];
        var dash = value.IndexOf('-');
        var pre = dash >= 0 ? value[(dash + 1)..] : "";
        if (dash >= 0 && pre.Length == 0) return false;
        var core = dash >= 0 ? value[..dash] : value;
        var parts = core.Split('.');
        if (parts.Length == 0 || parts.Length > 3) return false;

        int? major = null, minor = null, patch = null;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part is "*" or "x" or "X") break;
            if (!int.TryParse(part, out var number) || number < 0) return false;
            if (i == 0) major = number;
            else if (i == 1) minor = number;
            else patch = number;
        }
        if (pre.Length > 0 && (major is null || minor is null || patch is null)) return false;
        partial = new Partial(major, minor, patch, pre);
        return true;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "dshl-dsh-updater");
        return client;
    }
}
