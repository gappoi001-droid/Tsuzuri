using System.Text.RegularExpressions;

namespace VNsave.Core;

public sealed record TyranoConfig(bool SavesToFile, string? ProjectId, string? Title);

// TyranoScript keeps its settings in data/system/Config.tjs as ";key=value" lines. With ";configSave=file" the
// Electron / NW.js builds write "<projectID>_tyrano_data.sav" (slots) and "<projectID>_sf.sav" (system flags)
// next to the executable (or inside _storage/ on newer Tyrano v5 Electron templates).
public static partial class Tyrano
{
    private static readonly string[] ConfigPaths =
    [
        "resources/app.asar.unpacked/data/system/Config.tjs",
        "resources/app_unpacked/data/system/Config.tjs",
        "resources/app/data/system/Config.tjs",
        "data/system/Config.tjs",
        "package.nw/data/system/Config.tjs"
    ];

    public static TyranoConfig? Find(string installDirectory)
    {
        // KiriKiri games also use data/system/Config.tjs; never misidentify a .xp3 KiriKiri game as TyranoScript.
        if (EngineConfigs.HasFiles(installDirectory, "*.xp3"))
            return null;

        bool webRuntime = LooksLikeWebRuntime(installDirectory) ||
            Directory.Exists(Path.Combine(installDirectory, "tyrano")) ||
            File.Exists(Path.Combine(installDirectory, "index.html"));

        foreach (string relative in ConfigPaths)
        {
            string path = Path.Combine(installDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            // Without the settings nothing says how the game saves, so it is not reported as saving to the browser.
            if (EngineConfigs.TryReadText(path) is not { } config) return null;
            string[] lines = EngineConfigs.SplitLines(config);
            if (!webRuntime && !LooksLikeTyranoConfig(lines)) continue;
            return Parse(lines);
        }
        string asar = Path.Combine(installDirectory, "resources", "app.asar");
        if (File.Exists(asar) && EngineConfigs.TryReadAsarText(asar, "data/system/Config.tjs") is { } text)
            return Parse(EngineConfigs.SplitLines(text));
        return null;
    }

    private static bool LooksLikeTyranoConfig(string[] lines) =>
        lines.Any(l =>
        {
            var m = Setting().Match(l);
            return m.Success && (m.Groups[1].Value.Equals("configSave", StringComparison.OrdinalIgnoreCase) ||
                                 m.Groups[1].Value.Equals("projectID", StringComparison.OrdinalIgnoreCase));
        });

    public static TyranoConfig Parse(IEnumerable<string> lines)
    {
        string? save = null, project = null, title = null;
        foreach (string line in lines)
        {
            var match = Setting().Match(line);
            if (!match.Success) continue;
            string key = match.Groups[1].Value, value = match.Groups[2].Value;
            if (key.Equals("configSave", StringComparison.OrdinalIgnoreCase)) save = value;
            else if (key.Equals("projectID", StringComparison.OrdinalIgnoreCase)) project = value;
            else if (key.Equals("System.title", StringComparison.OrdinalIgnoreCase)) title = value;
        }
        // The default is webstorage; explicit "file" (or "storage" in custom file plugins) writes .sav files.
        bool fileMode = string.Equals(save, "file", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(save, "storage", StringComparison.OrdinalIgnoreCase);
        return new(fileMode,
            project is not null && ProjectId().IsMatch(project) ? project : null,
            string.IsNullOrWhiteSpace(title) ? null : title);
    }

    public static bool LooksLikeWebRuntime(string directory) => File.Exists(Path.Combine(directory, "resources", "app.asar")) ||
        Directory.Exists(Path.Combine(directory, "resources", "app")) ||
        File.Exists(Path.Combine(directory, "package.nw")) || Directory.Exists(Path.Combine(directory, "package.nw")) ||
        File.Exists(Path.Combine(directory, "nw.dll"));

    [GeneratedRegex(@"^\s*;\s*([A-Za-z_][A-Za-z0-9_.]*)\s*=\s*(.*?)\s*$")]
    private static partial Regex Setting();
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex ProjectId();
}
