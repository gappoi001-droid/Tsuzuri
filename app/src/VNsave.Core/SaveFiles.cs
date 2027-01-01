using System.IO.Enumeration;

namespace VNsave.Core;

// A save location is either a whole folder, or only the files directly in a folder that match one or more ';'-separated patterns.
// The pattern form exists for engines such as TyranoScript, NScripter, or RPG Maker that write saves next to the game's executable,
// where every other file in the folder belongs to the game and must never be read into or replaced by a snapshot.
public static class SaveFiles
{
    // Executables, archives and compiled scripts of the engines Tsuzuri knows. A whole folder holding one is the game, not a save folder.
    public static readonly HashSet<string> GameArchives = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".xp3", ".pck", ".arc", ".pak", ".vpk", ".dat2", ".asar",
        ".pfs", ".ypf", ".int", ".pack", ".cpz", ".npa", ".npk", ".noa", ".hcb", ".mjo", ".fa",
        ".afa", ".ald", ".nsa", ".sar", ".wolf", ".rpa", ".rgssad", ".rgss2a", ".rgss3a", ".rpyc",
        ".pac", ".paz", ".alf", ".gxp", ".warc", ".lpk", ".mbl", ".rio", ".ici", ".xfl", ".ykc", ".dts", ".rts"
    };

    // A pattern also never names these, which sit beside a game's executable. A save folder may hold them, so they do not reject a whole folder.
    public static readonly HashSet<string> GameExtensions = new(GameArchives.Concat([".lnk", ".bin", ".ico"]), StringComparer.OrdinalIgnoreCase);

    // Games keep scripts and settings under these too (nscript.dat, 0.txt, Seen.txt, Gameexe.ini),
    // so a pattern for them must start with a literal name: "save*.dat" or "kidoku.dat", never "*.dat".
    private static readonly HashSet<string> SharedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".dat", ".txt", ".ini", ".cfg", ".json", ".xml" };

    public static IEnumerable<string> Enumerate(SaveLocation location) =>
        location.Pattern is null ? PathSafety.Files(location.Path) : Matching(location.Path, location.Pattern);

    // Top level only: a pattern location never descends into the game's subfolders.
    public static IEnumerable<string> Matching(string folder, string pattern)
    {
        ValidatePattern(pattern);
        PathSafety.NoLinks(folder);
        if (!Directory.Exists(folder)) yield break;
        foreach (string file in Directory.EnumerateFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!Matches(pattern, Path.GetFileName(file))) continue;
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new UserError("保存先内のリンクは使えません。");
            yield return file;
        }
    }

    public static bool Matches(string pattern, string name)
    {
        foreach (string part in SplitPatterns(pattern))
            if (FileSystemName.MatchesSimpleExpression(part, name, ignoreCase: true)) return true;
        return false;
    }

    // Every ';'-separated segment must name a literal extension that is not a game file, so "*", "*.*" or "*.exe" can never select the game.
    public static void ValidatePattern(string pattern)
    {
        if (pattern.Length is 0 or > 128)
            throw new UserError("保存先のファイル名のパターンが不正です（例: edicius_*.sav）。");
        string[] parts = SplitPatterns(pattern);
        if (parts.Length == 0 || parts.Any(string.IsNullOrWhiteSpace))
            throw new UserError("保存先のファイル名のパターンが不正です（例: edicius_*.sav）。");
        foreach (string part in parts) ValidateSinglePattern(part);
    }

    private static string[] SplitPatterns(string pattern) => pattern.Split(';');

    private static void ValidateSinglePattern(string part)
    {
        string extension = Path.GetExtension(part);
        if (part.Length is 0 or > 64 || part.IndexOfAny(['/', '\\', ':']) >= 0 ||
            part.Replace("*", "").Replace("?", "").IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            extension.Length < 2 || extension.IndexOfAny(['*', '?']) >= 0 || GameExtensions.Contains(extension))
            throw new UserError("保存先のファイル名のパターンが不正です（例: edicius_*.sav）。");
        if (SharedExtensions.Contains(extension) && part[0] is '*' or '?')
            throw new UserError(extension + " はゲーム本体にも使われるため、先頭にセーブの名前を付けてください（例: save*" + extension + "）。");
    }
}
