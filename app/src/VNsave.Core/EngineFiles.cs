using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VNsave.Core;

// A folder below one of the KnownFolders keys, or below "Install".
public sealed record KnownPath(string Base, string RelativePath);

// Save folders that an engine derives from a name kept inside its own files.
public static partial class EngineConfigs
{
    private const int MaxXp3IndexBytes = 64 * 1024 * 1024;

    // KiriKiri's "datapath" option in <exe>.cf. Values are written as \xNN per character; $(vistapath) is the
    // roaming folder on every Windows this app runs on.
    public static KnownPath? FindKiriKiriDataPath(string executablePath)
    {
        foreach (string extension in new[] { ".cf", ".cfu" })
        {
            string path = Path.ChangeExtension(executablePath, extension);
            if (!File.Exists(path)) continue;
            foreach (string line in ReadLines(path))
                if (KiriKiriDataPathOption().Match(line) is { Success: true } option && ParseKiriKiriDataPath(option.Groups[1].Value) is { } found) return found;
        }
        return null;
    }

    public static KnownPath? ParseKiriKiriDataPath(string value)
    {
        string text = HexCharacter().Replace(value, m => ((char)ushort.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
        var match = KiriKiriPathVariable().Match(text);
        if (!match.Success) return null;
        string? root = match.Groups[1].Value.ToLowerInvariant() switch
        {
            "exepath" => "Install", "personalpath" => "Documents", "appdatapath" or "vistapath" => "Roaming", "savedgamespath" => "SavedGames", _ => null
        };
        string relative = match.Groups[2].Value.Replace('\\', '/').Trim('/');
        return root is null || relative.Length == 0 || relative.Contains(':') || relative.Split('/').Contains("..") ? null : new(root, relative);
    }

    // A small text file in a KiriKiri .xp3 archive. Archives marked as protected are left alone.
    public static string? TryReadXp3Text(string archive, string name)
    {
        try
        {
            using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new BinaryReader(stream);
            if (!reader.ReadBytes(11).AsSpan().SequenceEqual(Xp3Magic)) return null;
            long index = reader.ReadInt64();
            if (index == 0x17) { stream.Position = 32; index = reader.ReadInt64(); }
            if (index <= 0 || index >= stream.Length) return null;
            stream.Position = index;
            bool packed = (reader.ReadByte() & 7) == 1;
            long size = reader.ReadInt64(), full = packed ? reader.ReadInt64() : size;
            if (size is <= 0 or > MaxXp3IndexBytes || full is <= 0 or > MaxXp3IndexBytes || size > stream.Length - stream.Position) return null;
            byte[] entries = Unpack(reader.ReadBytes((int)size), packed, (int)full);

            foreach (var (tag, entry) in Chunks(entries))
            {
                if (tag != "File") continue;
                var parts = Chunks(entry).ToArray();
                byte[] info = parts.FirstOrDefault(p => p.Tag == "info").Data ?? [], segment = parts.FirstOrDefault(p => p.Tag == "segm").Data ?? [];
                if (info.Length < 22 || segment.Length != 28) continue; // one segment: enough for a settings file
                int letters = BinaryPrimitives.ReadUInt16LittleEndian(info.AsSpan(20));
                if (info.Length < 22 + letters * 2 || !Encoding.Unicode.GetString(info, 22, letters * 2).Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                if ((BinaryPrimitives.ReadUInt32LittleEndian(info) & 0x80000000) != 0) return null;
                long at = BinaryPrimitives.ReadInt64LittleEndian(segment.AsSpan(4)), original = BinaryPrimitives.ReadInt64LittleEndian(segment.AsSpan(12)), stored = BinaryPrimitives.ReadInt64LittleEndian(segment.AsSpan(20));
                if (at < 0 || stored is <= 0 or > MaxConfigBytes || original is <= 0 or > MaxConfigBytes || at > stream.Length - stored) return null;
                stream.Position = at;
                return DecodeBytes(Unpack(reader.ReadBytes((int)stored), (BinaryPrimitives.ReadUInt32LittleEndian(segment) & 7) == 1, (int)original));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        return null;
    }

    private static byte[] Unpack(byte[] bytes, bool packed, int full)
    {
        if (!packed) return bytes;
        using var zlib = new ZLibStream(new MemoryStream(bytes), CompressionMode.Decompress);
        byte[] result = new byte[full];
        return result[..zlib.ReadAtLeast(result, full, throwOnEndOfStream: false)];
    }

    private static IEnumerable<(string Tag, byte[] Data)> Chunks(byte[] bytes)
    {
        for (int at = 0; at + 12 <= bytes.Length;)
        {
            long size = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(at + 4));
            if (size < 0 || size > bytes.Length - at - 12) yield break;
            yield return (Encoding.ASCII.GetString(bytes, at, 4), bytes[(at + 12)..(at + 12 + (int)size)]);
            at += 12 + (int)size;
        }
    }

    // KiriKiri's scrambled text: FE FE, the mode, then a UTF-16 mark.
    private static string? DecodeKiriKiriText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 5 || bytes[0] != 0xFE || bytes[1] != 0xFE || bytes[2] > 2 || bytes[3] != 0xFF || bytes[4] != 0xFE) return null;
        int mode = bytes[2];
        byte[] body = bytes[5..].ToArray();
        if (mode == 2)
        {
            long full = body.Length < 16 ? 0 : BinaryPrimitives.ReadInt64LittleEndian(body.AsSpan(8));
            if (full is <= 0 or > MaxConfigBytes) return null;
            try { return Encoding.Unicode.GetString(Unpack(body[16..], true, (int)full)); }
            catch (InvalidDataException) { return null; }
        }
        var text = new StringBuilder(body.Length / 2);
        for (int i = 0; i + 1 < body.Length; i += 2)
        {
            int c = body[i] | body[i + 1] << 8;
            text.Append((char)(mode == 1 ? (c & 0xAAAA) >> 1 | (c & 0x5555) << 1 : c >= 0x20 ? c ^ ((c & 0xFE) << 8 ^ 1) : c));
        }
        return text.ToString();
    }

    // Where an Electron or NW.js game keeps what it saves "in the browser". The folder is named after the app, and templates
    // leave the same name in every game made with them: such a folder belongs to all of them, so it is not offered.
    public static KnownPath? FindWebStorage(string installDirectory)
    {
        string At(string relative) => Path.Combine(installDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
        foreach (string folder in new[] { "resources/app", "resources/app_unpacked", "resources/app.asar.unpacked" })
            if (File.Exists(At(folder + "/package.json")) && PackageName(ReadText(At(folder + "/package.json")), product: true) is { } name) return Electron(name);
        if (File.Exists(At("resources/app.asar"))) return TryReadAsarText(At("resources/app.asar"), "package.json") is { } json && PackageName(json, product: true) is { } name ? Electron(name) : null;
        string? package = File.Exists(At("package.nw/package.json")) ? ReadText(At("package.nw/package.json")) : File.Exists(At("package.nw")) ? TryReadZipText(At("package.nw"), "package.json")
            : File.Exists(At("nw.dll")) && File.Exists(At("package.json")) ? ReadText(At("package.json")) : null;
        return package is not null && PackageName(package, product: false) is { } app ? new("Local", app + "/User Data/Default/Local Storage") : null;

        static KnownPath Electron(string name) => new("Roaming", name + "/Local Storage");
    }

    private static readonly HashSet<string> TemplateNames = new(StringComparer.OrdinalIgnoreCase)
    { "tyranogame", "tyranoscript", "tyranobuilder", "tyrano", "electron", "nw", "nwjs", "nw.js", "app", "game", "mygame", "my-app", "myapp", "test", "sample", "project1", "rmmz-game" };

    private static string? PackageName(string json, bool product)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            string? Text(string key) => document.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
            string? name = (product ? Text("productName") : null) ?? Text("name");
            return name is not null && IsSafeSingleSegment(name) && !TemplateNames.Contains(name) ? name : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
    }

    private static string? TryReadZipText(string path, string name)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(name) is not { Length: > 0 and <= MaxConfigBytes } entry) return null;
            using var content = entry.Open();
            byte[] bytes = new byte[entry.Length];
            return DecodeBytes(bytes.AsSpan(0, content.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    // GameMaker saves to %LOCALAPPDATA%\<project>. data.win starts with FORM and GEN8, which point at the project's name.
    public static string? FindGameMakerName(string installDirectory)
    {
        try
        {
            using var stream = new FileStream(Path.Combine(installDirectory, "data.win"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] head = new byte[60];
            if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || !head.AsSpan(0, 4).SequenceEqual("FORM"u8) || !head.AsSpan(8, 4).SequenceEqual("GEN8"u8)) return null;
            long at = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(56)); // the letters; their count stands before them
            if (at < 4 || at >= stream.Length) return null;
            stream.Position = at - 4;
            byte[] text = new byte[100];
            int read = stream.ReadAtLeast(text, text.Length, throwOnEndOfStream: false);
            uint length = read < 4 ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(text);
            if (length is 0 or > 96 || read < 4 + length) return null;
            string name = Encoding.UTF8.GetString(text, 4, (int)length);
            return IsSafeSingleSegment(name) ? name : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    // <Exe>_Data/app.info holds the company and the product, one to a line.
    public static string? FindUnityTitle(string executablePath)
    {
        string path = Path.Combine(Path.GetDirectoryName(executablePath)!, Path.GetFileNameWithoutExtension(executablePath) + "_Data", "app.info");
        return File.Exists(path) && ReadLines(path) is { Length: >= 2 } lines && lines[1].Trim() is { Length: > 0 } title ? title : null;
    }

    // Adobe AIR keeps an app's files in %APPDATA%\<id>\Local Store.
    public static string? FindAirId(string installDirectory)
    {
        string path = Path.Combine(installDirectory, "META-INF", "AIR", "application.xml");
        if (!File.Exists(path)) return null;
        try { return XDocument.Parse(ReadText(path)).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "id")?.Value.Trim() is { } id && IsSafeSingleSegment(id) ? id : null; }
        catch (System.Xml.XmlException) { return null; }
    }

    // A Godot game exported as one file ends with the mark of the pack inside it.
    public static bool HasEmbeddedGodotPack(string executablePath)
    {
        try
        {
            using var stream = new FileStream(executablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < 1024) return false;
            stream.Position = stream.Length - 4;
            byte[] tail = new byte[4];
            return stream.ReadAtLeast(tail, 4, throwOnEndOfStream: false) == 4 && tail.AsSpan().SequenceEqual("GDPC"u8);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private static readonly byte[] Xp3Magic = [0x58, 0x50, 0x33, 0x0D, 0x0A, 0x20, 0x0A, 0x1A, 0x8B, 0x67, 0x01];

    [GeneratedRegex(@"^\s*-{0,2}datapath\s*=\s*""?(.*?)""?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex KiriKiriDataPathOption();
    [GeneratedRegex(@"\\x([0-9A-Fa-f]{1,4})")]
    private static partial Regex HexCharacter();
    [GeneratedRegex(@"^\$\((\w+)\)[\\/]*(.*)$")]
    private static partial Regex KiriKiriPathVariable();
}
