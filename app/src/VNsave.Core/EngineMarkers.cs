using System.Text;

namespace VNsave.Core;

// Engines told apart by what lies beside the executable: file names, or the first bytes of an archive, which are
// surer than an extension such as .arc or .pac that several engines share. Asked only when no other rule knew the engine.
// Folders holds the save folders known for certain. For the others the engine is named, and the saves are found by the
// usual folder names, the title in the known folders, or LooseSavePattern.
public sealed record EngineMarker(string Engine, string[] Folders, string[] Files, string[] Signatures)
{
    // In Files, "a+b" needs both.
    private static readonly EngineMarker[] All =
    [
        new("Softpal", ["save"], ["dll/PAL.dll", "PAL.dll"], ["PAC "]),
        new("Majiro", ["savedata"], [], ["MajiroArcV"]),
        new("BGI / Ethornell", ["save"], ["sysprg.arc"], ["PackFile    ", "BURIKO ARC"]),
        new("CatSystem2", ["save"], [], ["KIF\0"]),
        new("YU-RIS", ["save"], [], ["YPF\0"]),
        new("EntisGLS", ["save"], [], ["Entis\u001a"]),
        new("Escude", ["save"], [], ["ACPXPK01", "ESC-ARC"]),
        new("CMVS", ["savedata"], [], ["CPZ5", "CPZ6", "CPZ7"]),
        new("吉里吉里", ["savedata"], [], ["XP3\r\n"]),
        new("System4 (AliceSoft)", ["SaveData"], [], ["AFAH"]),
        new("SRPG Studio", ["save"], ["data.dts+runtime.rts"], []),
        new("System3.x (AliceSoft)", [], ["*.ald"], []),
        new("AGE (Eushully)", [], ["SYS5INI.BIN", "SYS4INI.BIN", "*.alf"], []),
        new("MUSICA (minori)", [], ["scr.paz", "*.paz"], []),
        new("NeXAS", [], ["Script.pac+System.pac", "Script.pac+Config.pac"], ["PAC\0"]),
        new("rUGP (age)", [], ["*.rio+*.ici"], []),
        new("Malie (light)", [], ["malie.exe", "malie.ini"], ["LIBP"]),
        new("CIRCUS", [], ["AdvData/*"], []),
        new("ExHIBIT (RetouchSystem)", [], ["rld/*.rld", "*.gyu"], []),
        new("AI5WIN / AI6WIN (elf・シルキーズ)", [], ["AI5WIN.exe", "AI6WIN.exe", "AI5ENG.cfg"], []),
        new("Leaf / AQUAPLUS", [], [], ["LEAFPACK", "KCAP"]),
        new("IKURA GDL", [], [], ["SM2MPX10"]),
        new("ShiinaRio", [], ["*.warc"], ["WARC 1."]),
        new("RScript (Liar-soft)", [], ["*.xfl"], []),
        new("Lucifen", [], ["SCRIPT.LPK", "SYS.LPK"], []),
        new("YUKA", [], [], ["YKC001"]),
        new("TanukiSoft", [], [], ["TArc1."]),
        new("Tactics", [], [], ["TACTICS_ARC_FILE"]),
        new("GXP (Astronauts)", [], [], ["GXP\0"]),
        new("Marble", [], ["mg_data*.mbl"], []),
        new("LucaSystem", [], ["SCRIPT.PAK", "files/SCRIPT.PAK"], []),
        new("Adventure Game Studio", [], ["acsetup.cfg"], [])
    ];

    private static readonly string[] ArchiveExtensions = [".arc", ".pac", ".pak", ".dat", ".int", ".ypf", ".noa", ".bin", ".cpz", ".xp3", ".afa", ".war", ".ykc", ".gxp", ".lib", ".tac"];

    public static EngineMarker? Find(string directory) =>
        All.FirstOrDefault(m => m.Files.Any(rule => rule.Split('+').All(name => Exists(directory, name)))) ??
        (Heads(directory) is { Length: > 0 } heads ? All.FirstOrDefault(m => m.Signatures.Any(s => heads.Any(h => h.StartsWith(s, StringComparison.Ordinal)))) : null);

    private static bool Exists(string directory, string name)
    {
        string path = Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar));
        return EngineConfigs.HasFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path));
    }

    private static string[] Heads(string directory)
    {
        var heads = new HashSet<string>(StringComparer.Ordinal);
        foreach (string folder in new[] { directory, Path.Combine(directory, "data"), Path.Combine(directory, "arc") })
        {
            string[] files;
            try { files = Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Where(f => ArchiveExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).Take(60).ToArray() : []; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            foreach (string file in files)
                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    byte[] head = new byte[16];
                    heads.Add(Encoding.Latin1.GetString(head, 0, stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return heads.ToArray();
    }

    // Saves kept beside the executable, by names that no engine uses for its own files. Null when there are none yet.
    public static string? LooseSavePattern(string directory)
    {
        string[] found = new[] { "*.sav", "*.save", "*.sud", "*.ksd", "*.asd", "*.svd", "save*.dat" }.Where(p => EngineConfigs.HasFiles(directory, p)).ToArray();
        return found.Length == 0 ? null : string.Join(';', found);
    }
}
