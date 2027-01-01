using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace VNsave.Core;

public sealed record KiriKiriHint(string? Title, string? SaveBase, string? SaveRelativePath);
public sealed record CatSystem2Hint(string? Title, string? Brand, string? VCode, string? SaveFolder);
public sealed record RealLiveHint(string? Title, string? SaveFolder);
public sealed record AliceSoftHint(string? Title, string? SaveFolder);
public sealed record RenpyHint(string? Title, string? SaveDirectory);
public sealed record UninstallHint(string? DisplayName, string? Publisher);

// Lightweight, zero-dependency readers for common visual novel engine configuration files and archives.
public static partial class EngineConfigs
{
    private const int MaxConfigBytes = 512 * 1024;
    private const int MaxAsarHeaderBytes = 16 * 1024 * 1024;

    static EngineConfigs()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    // A file that cannot be read (locked, no access) counts as empty, so one such file does not stop the whole detection.
    public static string ReadText(string path) => TryReadText(path) ?? "";

    // Null when the file cannot be read, for callers that conclude something from a setting being absent.
    public static string? TryReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int len = (int)Math.Min(stream.Length, MaxConfigBytes);
            byte[] bytes = new byte[len];
            int read = stream.ReadAtLeast(bytes, len, throwOnEndOfStream: false);
            return DecodeBytes(bytes.AsSpan(0, read));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool HasFiles(string directory, string pattern)
    {
        try { return Directory.Exists(directory) && Directory.EnumerateFiles(directory, pattern).Any(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public static string[] ReadLines(string path) => SplitLines(ReadText(path));
    public static string[] SplitLines(string text) => text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

    public static string DecodeBytes(ReadOnlySpan<byte> bytes)
    {
        if (DecodeKiriKiriText(bytes) is { } scrambled) return scrambled;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(932).GetString(bytes);
        }
    }

    // Reads a small text entry directly from an Electron .asar archive without loading the whole archive into memory.
    public static string? TryReadAsarText(string asarPath, string relativePath)
    {
        try
        {
            using var stream = new FileStream(asarPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < 16) return null;
            Span<byte> preamble = stackalloc byte[16];
            if (stream.ReadAtLeast(preamble, 16, throwOnEndOfStream: false) < 16) return null;
            uint sizePickle = BinaryPrimitives.ReadUInt32LittleEndian(preamble[0..4]);
            uint headerPickleSize = BinaryPrimitives.ReadUInt32LittleEndian(preamble[4..8]);
            uint jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(preamble[12..16]);
            if (sizePickle != 4 || jsonLength == 0 || jsonLength > MaxAsarHeaderBytes || headerPickleSize < jsonLength + 8) return null;
            long dataBaseOffset = 8L + headerPickleSize;
            if (dataBaseOffset > stream.Length || 16L + jsonLength > stream.Length) return null;

            byte[] headerBytes = new byte[jsonLength];
            if (stream.ReadAtLeast(headerBytes, (int)jsonLength, throwOnEndOfStream: false) < (int)jsonLength) return null;
            using var doc = JsonDocument.Parse(headerBytes);
            JsonElement current = doc.RootElement;
            string[] segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++)
            {
                if (!current.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Object) return null;
                JsonElement? matched = null;
                foreach (var prop in files.EnumerateObject())
                {
                    if (prop.Name.Equals(segments[i], StringComparison.OrdinalIgnoreCase)) { matched = prop.Value; break; }
                }
                if (matched is null) return null;
                current = matched.Value;
            }
            if (current.TryGetProperty("unpacked", out var unpacked) && unpacked.ValueKind == JsonValueKind.True) return null;
            if (!current.TryGetProperty("size", out var sizeEl) || !sizeEl.TryGetInt32(out int size) || size <= 0 || size > MaxConfigBytes) return null;
            if (!current.TryGetProperty("offset", out var offEl)) return null;
            if (!(offEl.ValueKind == JsonValueKind.String
                ? long.TryParse(offEl.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out long offset)
                : offEl.TryGetInt64(out offset))) return null;
            // Subtracted rather than added, since a forged offset near long.MaxValue would overflow the sum.
            if (offset < 0 || offset > stream.Length - dataBaseOffset - size) return null;

            stream.Position = dataBaseOffset + offset;
            byte[] payload = new byte[size];
            int got = stream.ReadAtLeast(payload, size, throwOnEndOfStream: false);
            return DecodeBytes(payload.AsSpan(0, got));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // KiriKiri 2 / KiriKiri Z KAG3 Config.tjs (unpacked in data/system/Config.tjs or root Config.tjs).
    public static KiriKiriHint? FindKiriKiri(string installDirectory)
    {
        foreach (string rel in new[] { "data/system/Config.tjs", "Config.tjs", "system/Config.tjs" })
        {
            string path = Path.Combine(installDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            // Skip TyranoScript Config.tjs (which uses ";configSave=").
            string[] lines = ReadLines(path);
            if (lines.Any(l => l.Contains("configSave", StringComparison.OrdinalIgnoreCase) || l.Contains("tyrano", StringComparison.OrdinalIgnoreCase)))
                continue;
            return ParseKiriKiri(lines);
        }
        return TryReadXp3Text(Path.Combine(installDirectory, "data.xp3"), "system/Config.tjs") is { } packed ? ParseKiriKiri(SplitLines(packed)) : null;
    }

    public static KiriKiriHint ParseKiriKiri(IEnumerable<string> lines)
    {
        string? title = null, saveBase = null, saveRel = null;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.StartsWith("//", StringComparison.Ordinal)) continue;
            // KAG3 uses either ";System.title = \"...\";" or "System.title = \"...\";"
            var titleMatch = KiriKiriTitle().Match(line);
            if (titleMatch.Success && !string.IsNullOrWhiteSpace(titleMatch.Groups[1].Value))
                title = titleMatch.Groups[1].Value.Trim();

            var saveMatch = KiriKiriSaveLocation().Match(line);
            if (saveMatch.Success)
            {
                string expr = saveMatch.Groups[1].Value.Trim();
                if (expr.StartsWith("System.personalPath", StringComparison.OrdinalIgnoreCase))
                    saveBase = "Documents";
                else if (expr.StartsWith("System.appDataPath", StringComparison.OrdinalIgnoreCase))
                    saveBase = "Roaming";
                else if (expr.StartsWith("System.exePath", StringComparison.OrdinalIgnoreCase))
                    saveBase = "Install";
                else if (expr.StartsWith("System.savedGamesPath", StringComparison.OrdinalIgnoreCase))
                    saveBase = "SavedGames";
                else if (expr[0] is '"' or '\'' && !expr.Contains("$(", StringComparison.Ordinal))
                    saveBase = "Install"; // KAG puts a bare folder name below the game's own folder.

                var literal = QuotedLiteral().Match(expr);
                if (saveBase is not null && literal.Success)
                {
                    string sub = literal.Groups[1].Value.Replace("\\\\", "/").Replace('\\', '/').Trim('/');
                    if (sub.Length > 0 && !sub.Contains(':') && !sub.Contains("..")) saveRel = sub;
                }
            }
        }
        return new(title, saveBase, saveRel);
    }

    // CatSystem2 startup.xml (in install root or config/startup.xml).
    public static CatSystem2Hint? FindCatSystem2(string installDirectory)
    {
        foreach (string rel in new[] { "startup.xml", "config/startup.xml", "system/startup.xml" })
        {
            string path = Path.Combine(installDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            try
            {
                var doc = XDocument.Parse(ReadText(path));
                string? ElementText(string name) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value.Trim();
                string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
                return new(Clean(ElementText("caption")) ?? Clean(ElementText("title")),
                    Clean(ElementText("vender")) ?? Clean(ElementText("brand")) ?? Clean(ElementText("maker")),
                    Clean(ElementText("vcode")),
                    Clean(ElementText("save")) ?? Clean(ElementText("savedir")));
            }
            catch (Exception error) when (error is System.Xml.XmlException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    // RealLive Gameexe.ini (#CAPTION="...", #SAVEDIR="...").
    public static RealLiveHint? FindRealLive(string installDirectory)
    {
        string ini = Path.Combine(installDirectory, "Gameexe.ini");
        if (!File.Exists(ini)) return null;
        string? title = null, save = null;
        foreach (string line in ReadLines(ini))
        {
            var cap = RealLiveDirective().Match(line);
            if (!cap.Success) continue;
            string key = cap.Groups[1].Value, val = cap.Groups[2].Value.Trim().Trim('"');
            if (key.Equals("CAPTION", StringComparison.OrdinalIgnoreCase) && val.Length > 0) title = val;
            else if (key.Equals("SAVEDIR", StringComparison.OrdinalIgnoreCase) && val.Length > 0) save = val.Trim('\\', '/');
        }
        return new(title, save);
    }

    // AliceSoft System40.ini / AliceStart.ini.
    public static AliceSoftHint? FindAliceSoft(string installDirectory)
    {
        foreach (string file in new[] { "System40.ini", "AliceStart.ini" })
        {
            string path = Path.Combine(installDirectory, file);
            if (!File.Exists(path)) continue;
            string? title = null, save = null;
            foreach (string line in ReadLines(path))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith(';')) continue;
                int eq = trimmed.IndexOf('=');
                if (eq <= 0) continue;
                string key = trimmed[..eq].Trim();
                string val = trimmed[(eq + 1)..].Trim().Trim('"');
                if (key.Equals("GameName", StringComparison.OrdinalIgnoreCase) && val.Length > 0) title = val;
                else if (key.Equals("SaveFolderName", StringComparison.OrdinalIgnoreCase) && val.Length > 0) save = val.Trim('\\', '/');
            }
            return new(title, save);
        }
        return null;
    }

    // Ren'Py game/options.rpy (plain script) or game/options.rpyc (RPC2 zlib-compressed pickle).
    public static RenpyHint FindRenpy(string installDirectory)
    {
        string? title = null, saveDir = null;
        string rpy = Path.Combine(installDirectory, "game", "options.rpy");
        if (File.Exists(rpy))
        {
            string text = ReadText(rpy);
            var saveMatch = RenpySaveDir().Match(text);
            if (saveMatch.Success && IsSafeSingleSegment(saveMatch.Groups[1].Value)) saveDir = saveMatch.Groups[1].Value;
            var nameMatch = RenpyConfigName().Match(text);
            if (nameMatch.Success && !string.IsNullOrWhiteSpace(nameMatch.Groups[1].Value)) title = nameMatch.Groups[1].Value.Trim();
        }
        if (saveDir is null)
        {
            string rpyc = Path.Combine(installDirectory, "game", "options.rpyc");
            if (File.Exists(rpyc)) saveDir = TryExtractRenpyRpycSaveDir(rpyc);
        }
        return new(title, saveDir);
    }

    private static string? TryExtractRenpyRpycSaveDir(string rpycPath)
    {
        try
        {
            using var fs = new FileStream(rpycPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length is < 24 or > 2 * 1024 * 1024) return null;
            Span<byte> header = stackalloc byte[22];
            if (fs.ReadAtLeast(header, 22, throwOnEndOfStream: false) < 22) return null;
            if (!Encoding.ASCII.GetString(header[0..10]).Equals("RENPY RPC2", StringComparison.Ordinal)) return null;
            uint slot = BinaryPrimitives.ReadUInt32LittleEndian(header[10..14]);
            uint start = BinaryPrimitives.ReadUInt32LittleEndian(header[14..18]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header[18..22]);
            if (slot != 1 || length == 0 || length > MaxConfigBytes || (long)start + length > fs.Length) return null;

            fs.Position = start;
            byte[] compressed = new byte[length];
            if (fs.ReadAtLeast(compressed, (int)length, throwOnEndOfStream: false) < (int)length) return null;
            using var input = new MemoryStream(compressed);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var decompressed = new MemoryStream();
            byte[] buf = new byte[8192];
            int total = 0, n;
            while ((n = zlib.Read(buf, 0, buf.Length)) > 0)
            {
                total += n;
                if (total > MaxConfigBytes) break;
                decompressed.Write(buf, 0, n);
            }
            string raw = Encoding.UTF8.GetString(decompressed.ToArray());
            var m = RenpySaveDir().Match(raw);
            if (m.Success && IsSafeSingleSegment(m.Groups[1].Value)) return m.Groups[1].Value;
            // Pickle form: save_directory followed closely by an ASCII/UTF-8 identifier such as Novel-1654321098
            var pm = RenpyPickleSaveDir().Match(raw);
            if (pm.Success && IsSafeSingleSegment(pm.Groups[1].Value)) return pm.Groups[1].Value;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return null;
    }

    // NScripter / ONScripter ";gameid" and ";value ...,savedir" header lines in 0.txt / 00.txt.
    public static (string? Title, string? SaveFolder) FindNScripter(string installDirectory)
    {
        foreach (string name in new[] { "0.txt", "00.txt", "nscript.txt" })
        {
            string path = Path.Combine(installDirectory, name);
            if (!File.Exists(path)) continue;
            string? title = null, saveDir = null;
            foreach (string line in ReadLines(path).Take(40))
            {
                string trimmed = line.Trim();
                if (!trimmed.StartsWith(';')) continue;
                var gameId = NScripterGameId().Match(trimmed);
                if (gameId.Success && !string.IsNullOrWhiteSpace(gameId.Groups[1].Value))
                    title = gameId.Groups[1].Value.Trim();
                var sd = NScripterSaveDir().Match(trimmed);
                if (sd.Success && IsSafeSingleSegment(sd.Groups[1].Value))
                    saveDir = sd.Groups[1].Value.Trim();
            }
            return (title, saveDir);
        }
        return (null, null);
    }

    // RPG Maker XP/VX/VX Ace Game.ini, RPG Maker 2000/2003 RPG_RT.ini, or MV/MZ System.json.
    public static string? FindRpgMakerTitle(string installDirectory)
    {
        foreach (var (file, key) in new[] { ("Game.ini", "Title"), ("RPG_RT.ini", "GameTitle") })
        {
            string path = Path.Combine(installDirectory, file);
            if (!File.Exists(path)) continue;
            foreach (string line in ReadLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    string val = line[(eq + 1)..].Trim().Trim('"');
                    if (val.Length > 0) return val;
                }
            }
        }
        foreach (string rel in new[] { "www/data/System.json", "data/System.json" })
        {
            string path = Path.Combine(installDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(ReadText(path));
                if (doc.RootElement.TryGetProperty("gameTitle", out var title) && title.GetString() is { Length: > 0 } s)
                    return s.Trim();
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { }
        }
        return null;
    }

    // Suika2 conf/config.txt ("window.title=...").
    public static string? FindSuikaTitle(string installDirectory)
    {
        string cfg = Path.Combine(installDirectory, "conf", "config.txt");
        if (!File.Exists(cfg)) return null;
        foreach (string line in ReadLines(cfg))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('#')) continue;
            int eq = trimmed.IndexOf('=');
            if (eq > 0 && trimmed[..eq].Trim().Equals("window.title", StringComparison.OrdinalIgnoreCase))
            {
                string val = trimmed[(eq + 1)..].Trim();
                if (val.Length > 0) return val;
            }
        }
        return null;
    }

    // Looks up Windows Uninstall registry entries matching the install directory to recover brand/publisher and Japanese title.
    public static UninstallHint? TryFindUninstall(string installDirectory)
    {
        string target = Path.GetFullPath(installDirectory).TrimEnd(Path.DirectorySeparatorChar);
        string? parent = Path.GetDirectoryName(target)?.TrimEnd(Path.DirectorySeparatorChar);
        var roots = new (RegistryKey Hive, string SubKey)[]
        {
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
        };

        foreach (var (hive, subKey) in roots)
        {
            try
            {
                using var uninstall = hive.OpenSubKey(subKey);
                if (uninstall is null) continue;
                foreach (string childName in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var entry = uninstall.OpenSubKey(childName);
                        string? loc = (entry?.GetValue("InstallLocation") as string)?.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar);
                        if (string.IsNullOrEmpty(loc)) continue;
                        if (loc.Equals(target, StringComparison.OrdinalIgnoreCase) ||
                            (parent is not null && loc.Equals(parent, StringComparison.OrdinalIgnoreCase)))
                        {
                            string? display = (entry?.GetValue("DisplayName") as string)?.Trim();
                            string? pub = (entry?.GetValue("Publisher") as string)?.Trim();
                            if (!string.IsNullOrEmpty(display) || !string.IsNullOrEmpty(pub))
                                return new(display, pub);
                        }
                    }
                    catch (Exception error) when (error is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
                }
            }
            catch (Exception error) when (error is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static bool IsSafeSingleSegment(string value) =>
        value.Length is > 0 and <= 96 && !value.Contains('\\') && !value.Contains('/') && !value.Contains(':') &&
        value is not ("." or "..") && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    [GeneratedRegex(@"^(?:;\s*)?System\.title\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex KiriKiriTitle();

    [GeneratedRegex(@"^(?:;\s*)?saveDataLocation\s*=\s*(.+?)\s*;?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex KiriKiriSaveLocation();

    [GeneratedRegex(@"[""']([^""']+)[""']")]
    private static partial Regex QuotedLiteral();

    [GeneratedRegex(@"^\s*#([A-Za-z0-9_]+)\s*=\s*(.+?)\s*$")]
    private static partial Regex RealLiveDirective();

    [GeneratedRegex(@"config\.save_directory\s*=\s*[""']([^""']+)[""']")]
    private static partial Regex RenpySaveDir();

    [GeneratedRegex(@"config\.name\s*=\s*(?:_\(\s*)?[""']([^""']+)[""']")]
    private static partial Regex RenpyConfigName();

    [GeneratedRegex(@"save_directory[^\n\r]{1,24}?([A-Za-z0-9_.\-]{2,80}-\d{6,14})")]
    private static partial Regex RenpyPickleSaveDir();

    [GeneratedRegex(@"^;\s*gameid\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NScripterGameId();

    [GeneratedRegex(@"savedir\s*=?\s*[""']?([A-Za-z0-9_\-]+)[""']?", RegexOptions.IgnoreCase)]
    private static partial Regex NScripterSaveDir();
}
