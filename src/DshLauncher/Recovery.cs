using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DshLauncher;

/// <summary>
/// Startup-failure recovery. An uncaught exception names the plugin package in
/// the startup log; the matching config entry is disabled through a
/// launcher-owned --patch overlay so the next start can come up without it.
/// </summary>
internal static class Recovery
{
    // node_modules/<name> or node_modules/@scope/<name>; the last segment of a
    // pnpm path (.../.pnpm/pkg@ver/node_modules/pkg/...) gives the package.
    private static readonly Regex ModuleSegment = new(@"node_modules[\\/](?:(@[^\\/\s:]+)[\\/])?([^\\/\s:]+)", RegexOptions.Compiled);
    private static readonly Regex IdLine = new(@"^\s*-\s+id:\s*(\S+)\s*$", RegexOptions.Compiled);
    private static readonly Regex NameLine = new(@"^\s+name:\s*(.+?)\s*$", RegexOptions.Compiled);

    public static string OverlayPath(string machineId) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DshLauncher", "auto-disable", machineId + ".yml");

    /// <summary>First plugin package named in the last fatal block of the log, or null.</summary>
    public static string? FindCrashingPackage(IReadOnlyList<string> lines)
    {
        var start = -1;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].Contains("fatal uncaught exception", StringComparison.OrdinalIgnoreCase))
            {
                start = i;
                break;
            }
        }
        if (start < 0) return null;

        for (var i = start; i < lines.Count; i++)
        {
            foreach (Match match in ModuleSegment.Matches(lines[i]))
            {
                var scope = match.Groups[1].Value;
                var name = match.Groups[2].Value;
                var at = name.LastIndexOf('@');
                if (at > 0) name = name[..at]; // pnpm version suffix
                if (name.Length == 0 || name[0] == '.') continue;
                var package = scope.Length > 0 ? scope + "/" + name : name;
                if (package.StartsWith("@deepseek-ai/", StringComparison.OrdinalIgnoreCase)) continue;
                return package;
            }
        }
        return null;
    }

    /// <summary>Unique config entry id whose name is the package, or null.</summary>
    public static string? FindEntryId(string dump, string package)
    {
        string? currentId = null;
        var ids = new List<string>();
        foreach (var raw in dump.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal)) continue;
            var idMatch = IdLine.Match(line);
            if (idMatch.Success)
            {
                currentId = idMatch.Groups[1].Value.Trim('\'', '"');
                continue;
            }
            if (currentId is null) continue;
            var nameMatch = NameLine.Match(line);
            if (!nameMatch.Success) continue;
            var name = nameMatch.Groups[1].Value.Trim().Trim('\'', '"');
            if (name.Equals(package, StringComparison.OrdinalIgnoreCase)) ids.Add(currentId);
            currentId = null;
        }
        return ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? ids[0] : null;
    }

    /// <summary>True when the overlay already disables the entry (no write needed).</summary>
    public static string AppendDisable(string? existing, string id)
    {
        var text = existing ?? "";
        var row = "- id: " + id;
        if (text.Split('\n').Any(line => line.Trim() == row)) return text;
        var builder = new StringBuilder(text);
        if (builder.Length > 0 && builder[^1] != '\n') builder.Append('\n');
        if (builder.Length == 0)
            builder.Append("# dshl: plugins disabled after a startup crash (delete a row to re-enable).\n");
        builder.Append(row).Append('\n').Append("  disabled: true\n");
        return builder.ToString();
    }

    /// <summary>Runnable checks (crash parser, auth URL selection): `dshl --selftest`.</summary>
    public static bool SelfTest()
    {
        // Auth URL selection: loopback is never offered as external, and the configured URL wins.
        if (AuthUrls.ExternalOf(null, new Uri("http://127.0.0.1:3080/?token=x")) is not null) return false;
        if (AuthUrls.ExternalOf(null, new Uri("https://minipc.example:10443/?token=x"))?.Authority != "minipc.example:10443") return false;
        if (AuthUrls.ExternalOf("https://public.example/", new Uri("http://127.0.0.1:3080/"))?.Host != "public.example") return false;

        var crash = new[]
        {
            "dsh: fatal uncaught exception: ReferenceError: hasDesktopPet is not defined",
            "    at HelperProcess.scheduleRestart (file:///C:/Users/x/.dsh/profiles/web/node_modules/dsh-pet/lib/index.js:4226:73)",
        };
        if (FindCrashingPackage(crash) != "dsh-pet") return false;
        if (FindCrashingPackage(new[] { "dsh: started on 3080" }) is not null) return false;
        if (FindCrashingPackage(new[]
            {
                "dsh: fatal uncaught exception: ReferenceError: x is not defined",
                "    at file:///C:/x/node_modules/.pnpm/dsh-pet@0.4.9/node_modules/dsh-pet/lib/index.js:1:1",
            }) != "dsh-pet") return false;

        const string dump = "- id: dsh-pet\n  name: dsh-pet\n- id: other\n  name: other\n";
        if (FindEntryId(dump, "dsh-pet") != "dsh-pet") return false;
        if (FindEntryId(dump, "missing") is not null) return false;

        var once = AppendDisable(null, "dsh-pet");
        return once.Contains("- id: dsh-pet", StringComparison.Ordinal) && AppendDisable(once, "dsh-pet") == once;
    }
}
