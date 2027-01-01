using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace VNsave.Core;

public sealed class KnownFolders
{
    public Dictionary<string, string> Paths { get; }
    public KnownFolders(Dictionary<string, string> paths) => Paths = paths;
    public static KnownFolders Windows() => new(new()
    {
        ["Documents"] = Get("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
        ["SavedGames"] = Get("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4"),
        ["Roaming"] = Get("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D"),
        ["Local"] = Get("F1B32785-6FBA-4FCF-9D55-7B8E7F157091"),
        ["LocalLow"] = Get("A520A1A4-1780-4FF6-BD18-167343C5AF16"),
        // From 1.5.0. Earlier versions do not know these two and ask for the folder on the other PC.
        ["ProgramData"] = Get("62AB5D82-FDC1-4DC3-A9DD-070D1D495D97"),
        ["PublicDocuments"] = Get("ED4824AF-DCE4-45A8-81E2-FC7965083634"),
        ["ProgramFiles"] = Get("905E63B6-C1BF-494E-B29C-65B732D3D21A"),
        ["ProgramFilesX86"] = Get("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E")
    });
    private static string Get(string value)
    {
        var id = new Guid(value);
        Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out var ptr));
        try { return Marshal.PtrToStringUni(ptr)!; } finally { Marshal.FreeCoTaskMem(ptr); }
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    public LocationDefinition Describe(string id, string path, string install, string? pattern = null)
    {
        // Saves written next to the executable are the install folder itself plus a pattern.
        if (pattern is not null && Path.GetFullPath(path).TrimEnd('\\').Equals(Path.GetFullPath(install).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return new(id, "Install", "", pattern);
        foreach (var item in new[] { new KeyValuePair<string, string>("Install", install) }.Concat(Paths.Where(kv => !kv.Key.StartsWith("ProgramFiles", StringComparison.Ordinal))))
            if (PathSafety.Overlaps(item.Value, path) && Path.GetFullPath(path).StartsWith(Path.GetFullPath(item.Value).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                return new(id, item.Key, Path.GetRelativePath(item.Value, path).Replace('\\', '/'), pattern);
        return new(id, "Manual", "", pattern);
    }
    public string? Resolve(LocationDefinition location, string install)
    {
        if (location.Base == "Install" && location.RelativePath.Length == 0 && location.Pattern is not null) return Path.GetFullPath(install);
        string? root = location.Base == "Install" ? install : Paths.GetValueOrDefault(location.Base);
        return root is null || string.IsNullOrEmpty(location.RelativePath) ? null : PathSafety.Under(root, location.RelativePath);
    }
}

public sealed record GameIdentity(string ExecutablePath, string DisplayName, string ProductName, string CompanyName,
    string Arguments = "", string WorkingDirectory = "");
public sealed record SaveCandidate(string Path, string Reason, bool Exists = true, int FileCount = 0,
    DateTimeOffset? LastWriteUtc = null, bool CountCapped = false, string? Pattern = null, bool BrandFolder = false)
{
    public const int CountLimit = 10_000;
    public bool HasFiles => FileCount > 0;
    // What the user sees: the folder, or the folder with the file pattern for saves kept next to the executable.
    public string DisplayPath => Pattern is null ? Path : System.IO.Path.Combine(Path, Pattern);
    // Shows what is actually in the folder so the user can tell a guessed, unused location from the real one.
    public static SaveCandidate Inspect(string path, string reason, string? pattern = null)
    {
        if (!Directory.Exists(path)) return new(path, reason, Exists: false, Pattern: pattern);
        int count = 0;
        var latest = DateTime.MinValue;
        bool capped = false;
        try
        {
            IEnumerable<FileInfo> files = pattern is null
                ? new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                : SaveFiles.Matching(path, pattern).Select(file => new FileInfo(file));
            foreach (var file in files)
            {
                if (count == CountLimit) { capped = true; break; }
                count++;
                if (file.LastWriteTimeUtc > latest) latest = file.LastWriteTimeUtc;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or UserError) { }
        return new(path, reason, true, count, count > 0 ? new DateTimeOffset(latest, TimeSpan.Zero) : null, capped, pattern);
    }
    public string Summary => !Exists ? "未作成" : FileCount == 0 ? "空"
        : $"{FileCount}{(CountCapped ? "+" : "")} ファイル、最終更新 {LastWriteUtc!.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
    public override string ToString() => DisplayPath + "（" + Summary + "）  — " + Reason;
}
public sealed record DetectionResult(GameIdentity Identity, string Engine, SaveCandidate[] Candidates)
{
    // Chosen when the dialog opens: folders that hold files, the deepest of nested ones. A brand's folder is only offered,
    // because the files in it may be another title's.
    public bool IsPreselected(SaveCandidate candidate) => Usable(candidate) && !Candidates.Any(other => Usable(other) &&
        other.Path.Length > candidate.Path.Length && SaveLocationValidator.Conflicts(other.Path, other.Pattern, candidate.Path, candidate.Pattern));
    private static bool Usable(SaveCandidate candidate) => candidate.HasFiles && !candidate.BrandFolder;
}

public sealed partial class GameDetector(KnownFolders known)
{
    public static string ResolveShortcut(string path, out string arguments, out string workingDirectory)
    {
        arguments = ""; workingDirectory = "";
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return Path.GetFullPath(path);
        Type type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new UserError("ショートカットを開けません。");
        dynamic shell = Activator.CreateInstance(type)!;
        object? shortcut = null;
        try
        {
            shortcut = shell.CreateShortcut(Path.GetFullPath(path));
            dynamic link = shortcut;
            arguments = (string)link.Arguments;
            workingDirectory = (string)link.WorkingDirectory;
            return Path.GetFullPath((string)link.TargetPath);
        }
        finally
        {
            if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    public static void ValidateExecutable(string path)
    {
        if (!File.Exists(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new UserError("実行ファイルが見つかりません。");
        if (Path.GetFullPath(path).Split(Path.DirectorySeparatorChar).Any(p => p.Equals("steamapps", StringComparison.OrdinalIgnoreCase)))
            throw new UserError("Steam 版は対象外です。");
    }

    public DetectionResult Detect(string selected)
    {
        string exe = ResolveShortcut(selected, out string arguments, out string work);
        ValidateExecutable(exe);
        var info = FileVersionInfo.GetVersionInfo(exe);
        string directory = Path.GetDirectoryName(exe)!;

        // Many engines ship generic executables (nw.exe, cs2.exe, SiglusEngine.exe, Game.exe) and store the real title in engine configs or Uninstall registry.
        var cs2 = EngineConfigs.FindCatSystem2(directory);
        var uninstall = EngineConfigs.TryFindUninstall(directory);
        string? configTitle =
            Tyrano.Find(directory)?.Title
            ?? EngineConfigs.FindKiriKiri(directory)?.Title
            ?? cs2?.Title
            ?? EngineConfigs.FindRealLive(directory)?.Title
            ?? EngineConfigs.FindAliceSoft(directory)?.Title
            ?? EngineConfigs.FindRenpy(directory).Title
            ?? EngineConfigs.FindNScripter(directory).Title
            ?? EngineConfigs.FindRpgMakerTitle(directory)
            ?? EngineConfigs.FindSuikaTitle(directory)
            ?? EngineConfigs.FindUnityTitle(exe);

        string display = configTitle
            ?? (UsableName(info.ProductName) ? info.ProductName!.Trim() : null)
            ?? (UsableName(uninstall?.DisplayName) ? uninstall!.DisplayName! : null)
            ?? GuessDisplayName(info.ProductName, exe);

        string company = UsableCompany(info.CompanyName)
            ? info.CompanyName!.Trim()
            : cs2?.Brand ?? uninstall?.Publisher ?? info.CompanyName ?? "";

        var identity = new GameIdentity(exe, display, info.ProductName ?? "", company, arguments,
            string.IsNullOrWhiteSpace(work) ? directory : work);
        return Detect(identity);
    }

    public DetectionResult Detect(GameIdentity identity)
    {
        ValidateExecutable(identity.ExecutablePath);
        string directory = Path.GetFullPath(Path.GetDirectoryName(identity.ExecutablePath)!);
        string exeName = Path.GetFileNameWithoutExtension(identity.ExecutablePath);
        var candidates = new Dictionary<string, SaveCandidate>(StringComparer.OrdinalIgnoreCase);
        string engine = "不明";

        void Add(string path, string reason, bool required = false, bool brandFolder = false)
        {
            path = Path.GetFullPath(path);
            if ((required || Directory.Exists(path)) && !candidates.ContainsKey(path))
                candidates[path] = SaveCandidate.Inspect(path, reason) with { BrandFolder = brandFolder };
        }
        void AddByName(string path, string place)
        {
            string name = Path.GetFileName(path);
            if (Matches(name, TitleKeys(identity))) Add(path, place + "の名前一致");
            else if (Matches(name, BrandKeys(identity))) Add(path, place + "のブランド名一致（別のゲームのセーブも含むことがあります）", brandFolder: true);
        }
        void AddPattern(string pattern, string reason, bool required = true)
        {
            string key = directory + "|" + pattern;
            if (candidates.ContainsKey(key)) return;
            var inspected = SaveCandidate.Inspect(directory, reason, pattern);
            if (required || inspected.HasFiles) candidates[key] = inspected;
        }
        void AddKnown(KnownPath place, string reason, bool required = true, bool shared = false)
        {
            string? root = place.Base == "Install" ? directory : known.Paths.GetValueOrDefault(place.Base);
            if (root is null) return;
            try { Add(PathSafety.Under(root, place.RelativePath), reason, required, shared); }
            catch (UserError) { }
        }
        bool HasFilesMatching(string subDir, string searchPattern) =>
            EngineConfigs.HasFiles(string.IsNullOrEmpty(subDir) ? directory : Path.Combine(directory, subDir), searchPattern);

        // 1. KiriKiri 2 / KiriKiri Z (吉里吉里)
        if (HasFilesMatching("", "*.xp3") || HasFilesMatching("archive", "*.xp3") || HasFilesMatching("patch", "*.xp3") ||
            File.Exists(Path.Combine(directory, "tp_stub.dll")) || HasFilesMatching("", "krkr_*.dll"))
        {
            engine = "吉里吉里";
            Add(Path.Combine(directory, "savedata"), "吉里吉里 .xp3", true);
            if (EngineConfigs.FindKiriKiri(directory) is { SaveBase: { } baseKey, SaveRelativePath: { } relPath })
                AddKnown(new(baseKey, relPath), "吉里吉里 Config.tjs");
            if (EngineConfigs.FindKiriKiriDataPath(identity.ExecutablePath) is { } dataPath) AddKnown(dataPath, "吉里吉里 .cf の datapath");
            if (HasFilesMatching("", "*.ksd")) AddPattern("*.ksd", "吉里吉里 .ksd セーブ");
        }

        // 2. SiglusEngine & RealLive (VisualArt's / Key)
        if (File.Exists(Path.Combine(directory, "Scene.pck")) || File.Exists(Path.Combine(directory, "Gameexe.dat")))
        {
            engine = "SiglusEngine";
            Add(Path.Combine(directory, "savedata"), "SiglusEngine", true);
        }
        else if ((File.Exists(Path.Combine(directory, "Seen.txt")) || exeName.Contains("RealLive", StringComparison.OrdinalIgnoreCase)) &&
                 EngineConfigs.FindRealLive(directory) is { } realLive)
        {
            engine = "RealLive";
            string saveFolder = !string.IsNullOrEmpty(realLive.SaveFolder) ? realLive.SaveFolder : "savedata";
            try { Add(PathSafety.Under(directory, saveFolder.Replace('\\', '/')), "RealLive Gameexe.ini", true); }
            catch (UserError) { Add(Path.Combine(directory, "savedata"), "RealLive", true); }
        }

        // 3. Ren'Py (supports options.rpy, compiled options.rpyc, and <Title>-<timestamp> folders in %APPDATA%\RenPy)
        if (Directory.Exists(Path.Combine(directory, "renpy")) || HasFilesMatching("game", "*.rpa") || HasFilesMatching("game", "*.rpyc"))
        {
            engine = "Ren'Py";
            Add(Path.Combine(directory, "game", "saves"), "Ren'Py game/saves", true);
            if (known.Paths.TryGetValue("Roaming", out string? roaming))
            {
                string renpyRoot = Path.Combine(roaming, "RenPy");
                string? saveName = EngineConfigs.FindRenpy(directory).SaveDirectory;
                if (saveName is not null)
                {
                    try { Add(PathSafety.Under(renpyRoot, saveName), "Ren'Py config.save_directory", true); }
                    catch (UserError) { }
                }
                if (Directory.Exists(renpyRoot))
                {
                    foreach (string folder in SafeDirectories(renpyRoot))
                    {
                        string folderName = Path.GetFileName(folder);
                        if (Matches(folderName, TitleKeys(identity)) || MatchesRenpyTimestamped(folderName, identity))
                            Add(folder, "Ren'Py 保存先の名前");
                    }
                }
            }
        }

        // 4. Unity (supports <Exe>_Data or any *_Data/app.info + dedicated save subfolders). Before 2017.2 there was no UnityPlayer.dll.
        string unityData = Path.Combine(directory, exeName + "_Data");
        if (File.Exists(Path.Combine(directory, "UnityPlayer.dll")) || File.Exists(Path.Combine(unityData, "app.info")) ||
            File.Exists(Path.Combine(unityData, "globalgamemanagers")) || File.Exists(Path.Combine(unityData, "mainData")))
        {
            engine = "Unity";
            string primaryInfo = Path.Combine(directory, exeName + "_Data", "app.info");
            string? infoPath = File.Exists(primaryInfo) ? primaryInfo
                : SafeDirectories(directory, "*_Data").Select(d => Path.Combine(d, "app.info")).FirstOrDefault(File.Exists);
            if (infoPath is not null)
            {
                string[] lines = EngineConfigs.ReadLines(infoPath);
                if (lines.Length >= 2 && !string.IsNullOrWhiteSpace(lines[0]) && !string.IsNullOrWhiteSpace(lines[1]) &&
                    known.Paths.TryGetValue("LocalLow", out string? localLow))
                {
                    try
                    {
                        string unitySaveRoot = PathSafety.Under(localLow, lines[0].Trim() + "/" + lines[1].Trim());
                        Add(unitySaveRoot, "Unity app.info", true);
                        foreach (string sub in new[] { "Save", "Saves", "SaveData", "savedata", "UserData", "UtageSave" })
                            Add(Path.Combine(unitySaveRoot, sub), "Unity app.info 内の保存フォルダ");
                    }
                    catch (UserError) { }
                }
                string dataDir = Path.GetDirectoryName(infoPath)!;
                foreach (string sub in new[] { "SaveData", "Saves", "Save" })
                    Add(Path.Combine(dataDir, sub), "Unity Data 内の保存フォルダ");
            }
        }

        // 5. TyranoScript (unpacked Config.tjs or packed resources/app.asar) & Electron / NW.js
        if (Tyrano.Find(directory) is { } tyrano)
        {
            engine = tyrano.SavesToFile ? "TyranoScript" : "TyranoScript（ブラウザ保存・未対応）";
            if (!tyrano.SavesToFile && AddWebStorage()) engine = "TyranoScript（ブラウザ保存）";
            if (tyrano.SavesToFile)
            {
                Add(Path.Combine(directory, "_storage"), "TyranoScript _storage");
                AddPattern(tyrano.ProjectId is { } id ? id + "_*.sav" : "*.sav", "TyranoScript（ファイル保存）");
            }
        }
        else if (Tyrano.LooksLikeWebRuntime(directory) && !File.Exists(Path.Combine(directory, "www", "js", "rpg_core.js")) && !File.Exists(Path.Combine(directory, "js", "rmmz_core.js")))
        {
            if (Directory.Exists(Path.Combine(directory, "_storage")))
            {
                engine = "Electron / NW.js";
                Add(Path.Combine(directory, "_storage"), "Electron _storage");
            }
            if (HasFilesMatching("", "*.sav"))
            {
                engine = "Electron / NW.js";
                AddPattern("*.sav", "実行ファイルと同じフォルダの .sav");
            }
            if (!candidates.Values.Any(c => c.HasFiles) && AddWebStorage()) engine = "Electron / NW.js";
        }
        // Only a folder named like this game is its own for certain. Any other is offered, not chosen.
        bool AddWebStorage()
        {
            if (EngineConfigs.FindWebStorage(directory) is not { } storage) return false;
            bool own = Matches(storage.RelativePath.Split('/')[0], TitleKeys(identity));
            AddKnown(storage, own ? "ブラウザ保存（Local Storage）" : "ブラウザ保存（Local Storage。同じ名前で作られた別のゲームと共用のことがあります）", shared: !own);
            return true;
        }

        // 6. BGI / Ethornell (Buriko General Interpreter)
        if (File.Exists(Path.Combine(directory, "BGI.gdb")) || File.Exists(Path.Combine(directory, "sysgrp.arc")) ||
            File.Exists(Path.Combine(directory, "BHVC.dll")) ||
            (HasFilesMatching("", "data0*.arc") && (identity.ProductName.Contains("Ethornell", StringComparison.OrdinalIgnoreCase) || identity.ProductName.Contains("Buriko", StringComparison.OrdinalIgnoreCase) || exeName.Equals("BGI", StringComparison.OrdinalIgnoreCase))))
        {
            engine = "BGI / Ethornell";
            Add(Path.Combine(directory, "save"), "BGI / Ethornell", true);
            if (HasFilesMatching("", "*.sav")) AddPattern("*.sav", "BGI .sav セーブ");
        }

        // 7. Artemis Engine (*.pfs)
        if (File.Exists(Path.Combine(directory, "root.pfs")) || HasFilesMatching("", "*.pfs") || HasFilesMatching("", "*.pfs.000") || HasFilesMatching("archive", "*.pfs"))
        {
            engine = "Artemis Engine";
            Add(Path.Combine(directory, "save"), "Artemis Engine", true);
        }

        // 8. CatSystem2 (*.int / startup.xml)
        var catHint = EngineConfigs.FindCatSystem2(directory);
        if (catHint is not null || (File.Exists(Path.Combine(directory, "scene.int")) && File.Exists(Path.Combine(directory, "config.int"))) ||
            (HasFilesMatching("", "*.int") && (exeName.StartsWith("cs2", StringComparison.OrdinalIgnoreCase) || identity.ProductName.Contains("CatSystem", StringComparison.OrdinalIgnoreCase))))
        {
            engine = "CatSystem2";
            Add(Path.Combine(directory, "save"), "CatSystem2", true);
            if (catHint?.VCode is { } vcode && known.Paths.TryGetValue("Roaming", out string? roamingCs2))
            {
                try { Add(PathSafety.Under(Path.Combine(roamingCs2, "CatSystem2"), vcode), "CatSystem2 startup.xml (vcode)"); }
                catch (UserError) { }
            }
            if (catHint?.Title is { } csTitle && known.Paths.TryGetValue("Documents", out string? docsCs2))
            {
                try { Add(PathSafety.Under(Path.Combine(docsCs2, "CatSystem2"), csTitle), "CatSystem2 startup.xml"); }
                catch (UserError) { }
            }
        }

        // 9. YU-RIS (ysbin / *.ypf)
        if (Directory.Exists(Path.Combine(directory, "ysbin")) || HasFilesMatching("", "*.ypf") || HasFilesMatching("pac", "*.ypf"))
        {
            engine = "YU-RIS";
            Add(Path.Combine(directory, "save"), "YU-RIS", true);
            Add(Path.Combine(directory, "savedata"), "YU-RIS savedata");
        }

        // 10. QLIE (GameData/*.pack)
        if (HasFilesMatching("GameData", "*.pack"))
        {
            engine = "QLIE";
            Add(Path.Combine(directory, "SaveData"), "QLIE SaveData", true);
        }

        // 11. AdvHD / WillPlus (Rio.arc + Chip*.arc / Script.arc)
        if ((File.Exists(Path.Combine(directory, "Rio.arc")) && (HasFilesMatching("", "Chip*.arc") || File.Exists(Path.Combine(directory, "Script.arc")))) ||
            exeName.Equals("AdvHD", StringComparison.OrdinalIgnoreCase) || identity.ProductName.Contains("AdvHD", StringComparison.OrdinalIgnoreCase))
        {
            engine = "AdvHD (WillPlus)";
            Add(Path.Combine(directory, "SaveData"), "AdvHD SaveData", true);
        }

        // 12. Favorite / FVP (*.hcb)
        if (HasFilesMatching("", "*.hcb"))
        {
            engine = "FVP (FAVORITE)";
            Add(Path.Combine(directory, "save"), "FVP (FAVORITE)", true);
        }

        // 13. AliceSoft System4 (System40.ini / AliceStart.ini / *.afa)
        var alice = EngineConfigs.FindAliceSoft(directory);
        if (alice is not null || HasFilesMatching("", "*.afa"))
        {
            engine = "System4 (AliceSoft)";
            string aliceSave = !string.IsNullOrEmpty(alice?.SaveFolder) ? alice.SaveFolder : "SaveData";
            try { Add(PathSafety.Under(directory, aliceSave.Replace('\\', '/')), "System4 設定", true); }
            catch (UserError) { Add(Path.Combine(directory, "SaveData"), "System4 SaveData", true); }
            if (alice?.Title is { } aliceTitle && known.Paths.TryGetValue("Documents", out string? docsAlice))
            {
                try { Add(PathSafety.Under(Path.Combine(docsAlice, "AliceSoft"), aliceTitle), "System4 Documents"); }
                catch (UserError) { }
            }
        }

        // 14. CMVS / Purple software (*.cpz)
        if (HasFilesMatching("", "*.cpz"))
        {
            engine = "CMVS";
            Add(Path.Combine(directory, "savedata"), "CMVS .cpz", true);
            Add(Path.Combine(directory, "save"), "CMVS save");
        }

        // 15. Nitroplus (*.npa / *.npk)
        if (HasFilesMatching("", "*.npa") || HasFilesMatching("", "*.npk"))
        {
            engine = "Nitroplus";
            Add(Path.Combine(directory, "savedata"), "Nitroplus アーカイブ", true);
            Add(Path.Combine(directory, "save"), "Nitroplus save");
        }

        // 16. Majiro Script Engine (*.mjo or scenario.arc + stream*.arc)
        if (HasFilesMatching("", "*.mjo") || (File.Exists(Path.Combine(directory, "scenario.arc")) && (File.Exists(Path.Combine(directory, "stream.arc")) || HasFilesMatching("", "stream*.arc") || HasFilesMatching("", "data0*.arc"))))
        {
            engine = "Majiro";
            Add(Path.Combine(directory, "savedata"), "Majiro", true);
            Add(Path.Combine(directory, "save"), "Majiro save");
            if (HasFilesMatching("", "*.sav")) AddPattern("*.sav", "Majiro .sav セーブ");
        }

        // 17. EntisGLS (*.noa)
        if (HasFilesMatching("", "*.noa") || HasFilesMatching("data", "*.noa") || HasFilesMatching("arc", "*.noa"))
        {
            engine = "EntisGLS";
            Add(Path.Combine(directory, "save"), "EntisGLS", true);
            Add(Path.Combine(directory, "sav"), "EntisGLS sav");
        }

        // 18. Escude (*.fa)
        if (File.Exists(Path.Combine(directory, "script.fa")) || (HasFilesMatching("", "*.fa") && File.Exists(Path.Combine(directory, "image.fa"))))
        {
            engine = "Escude";
            Add(Path.Combine(directory, "save"), "Escude", true);
        }

        // 19. NScripter / ONScripter (never matches nscript.dat when using top-level patterns!)
        if (new[] { "nscript.dat", "nscript.___", "nscr_sec.dat", "onscript.nt2", "onscript.nt3", "pscript.dat", "pscript.utf" }.Any(name => File.Exists(Path.Combine(directory, name))) ||
            ((File.Exists(Path.Combine(directory, "0.txt")) || File.Exists(Path.Combine(directory, "00.txt"))) &&
             (File.Exists(Path.Combine(directory, "arc.nsa")) || File.Exists(Path.Combine(directory, "arc.sar")) || File.Exists(Path.Combine(directory, "nsa.dat")))))
        {
            engine = "NScripter / ONScripter";
            var (_, nsSaveDir) = EngineConfigs.FindNScripter(directory);
            if (nsSaveDir is not null)
            {
                try { Add(PathSafety.Under(directory, nsSaveDir), "NScripter savedir", true); }
                catch (UserError) { }
            }
            else
            {
                bool hasSubSave = Directory.Exists(Path.Combine(directory, "savedata")) || Directory.Exists(Path.Combine(directory, "save"));
                if (hasSubSave)
                {
                    Add(Path.Combine(directory, "savedata"), "NScripter savedata");
                    Add(Path.Combine(directory, "save"), "NScripter save");
                }
                // Safe explicit patterns that capture gloval.sav, kidoku.dat, NScrflog.dat, and save*.dat without touching nscript.dat / nsa.dat.
                AddPattern("gloval.sav;kidoku.dat;NScrflog.dat;save*.dat", "NScripter セーブファイル", required: !hasSubSave);
            }
        }

        // 20. LiveMaker / LiveNovel
        if (File.Exists(Path.Combine(directory, "live.dll")) || HasFilesMatching("", "*.lsb") || identity.ProductName.Contains("LiveMaker", StringComparison.OrdinalIgnoreCase))
        {
            engine = "LiveMaker";
            Add(Path.Combine(directory, "save"), "LiveMaker", true);
            if (HasFilesMatching("", "*.sav")) AddPattern("*.sav", "LiveMaker .sav セーブ");
        }

        // 21. Suika2 & Light.vn
        if ((File.Exists(Path.Combine(directory, "conf", "config.txt")) && File.Exists(Path.Combine(directory, "txt", "init.txt"))) ||
            exeName.Equals("suika", StringComparison.OrdinalIgnoreCase) || exeName.Equals("suika-pro", StringComparison.OrdinalIgnoreCase))
        {
            engine = "Suika2";
            Add(Path.Combine(directory, "sav"), "Suika2 sav", true);
        }
        if (exeName.Equals("Lightvn", StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(directory, "LightTests.dll")) ||
            File.Exists(Path.Combine(directory, "Data", "Scripts", "main.txt")))
        {
            engine = "Light.vn";
            Add(Path.Combine(directory, "Save"), "Light.vn Save", true);
        }

        // 22. RPG Maker MV / MZ / VX Ace / VX / XP / 2000・2003
        if (File.Exists(Path.Combine(directory, "www", "js", "rpg_core.js")))
        {
            engine = "RPG ツクール MV";
            Add(Path.Combine(directory, "www", "save"), "RPG ツクール MV", true);
        }
        if (File.Exists(Path.Combine(directory, "js", "rmmz_core.js")))
        {
            engine = "RPG ツクール MZ";
            Add(Path.Combine(directory, "save"), "RPG ツクール MZ", true);
        }
        if (File.Exists(Path.Combine(directory, "Game.rgss3a")) || HasFilesMatching("System", "RGSS3*.dll") || File.Exists(Path.Combine(directory, "Data", "System.rvdata2")))
        {
            engine = "RPG ツクール VX Ace";
            Add(Path.Combine(directory, "Save"), "RPG ツクール VX Ace Save");
            AddPattern("Save*.rvdata2", "RPG ツクール VX Ace (.rvdata2)");
        }
        else if (File.Exists(Path.Combine(directory, "Game.rgss2a")) || HasFilesMatching("", "RGSS2*.dll") || File.Exists(Path.Combine(directory, "Data", "System.rvdata")))
        {
            engine = "RPG ツクール VX";
            AddPattern("Save*.rvdata", "RPG ツクール VX (.rvdata)");
        }
        else if (File.Exists(Path.Combine(directory, "Game.rgssad")) || HasFilesMatching("", "RGSS1*.dll") || File.Exists(Path.Combine(directory, "Data", "System.rxdata")))
        {
            engine = "RPG ツクール XP";
            AddPattern("Save*.rxdata", "RPG ツクール XP (.rxdata)");
        }
        else if (File.Exists(Path.Combine(directory, "RPG_RT.ldb")) || File.Exists(Path.Combine(directory, "RPG_RT.ini")))
        {
            engine = "RPG ツクール 2000/2003";
            AddPattern("Save*.lsd", "RPG ツクール 2000/2003 (.lsd)");
        }

        // 23. WOLF RPG Editor (Data.wolf / Data/BasicData)
        if (File.Exists(Path.Combine(directory, "Data.wolf")) || Directory.Exists(Path.Combine(directory, "Data", "BasicData")) || HasFilesMatching("Data", "*.wolf"))
        {
            engine = "WOLF RPGエディター";
            Add(Path.Combine(directory, "Save"), "WOLF RPGエディター Save", true);
            if (Directory.Exists(Path.Combine(directory, "Data")))
                Add(Path.Combine(directory, "Data", "Save"), "WOLF RPGエディター Data/Save");
        }

        // 24. Godot Engine (<ExeName>.pck, excluding SiglusEngine's Scene.pck)
        if (!exeName.Equals("Scene", StringComparison.OrdinalIgnoreCase) && (File.Exists(Path.Combine(directory, exeName + ".pck")) || EngineConfigs.HasEmbeddedGodotPack(identity.ExecutablePath)))
        {
            engine = "Godot Engine";
            if (known.Paths.TryGetValue("Roaming", out string? roamingGodot))
            {
                string godotRoot = Path.Combine(roamingGodot, "Godot", "app_userdata");
                bool foundExisting = false;
                if (Directory.Exists(godotRoot))
                {
                    foreach (string folder in SafeDirectories(godotRoot))
                    {
                        if (Matches(Path.GetFileName(folder), TitleKeys(identity)))
                        {
                            Add(folder, "Godot app_userdata");
                            foundExisting = true;
                        }
                    }
                }
                if (!foundExisting && !string.IsNullOrWhiteSpace(identity.DisplayName))
                {
                    try { Add(PathSafety.Under(godotRoot, identity.DisplayName), "Godot app_userdata", true); }
                    catch (UserError) { }
                }
            }
        }

        // 25. Unreal Engine (root stub launcher or <Project>/Binaries/Win64/*-Shipping.exe)
        string? unrealProject = DetectUnrealProject(directory);
        if (unrealProject is not null && known.Paths.TryGetValue("Local", out string? localUnreal))
        {
            engine = "Unreal Engine";
            try { Add(PathSafety.Under(localUnreal, unrealProject + "/Saved/SaveGames"), "Unreal Engine SaveGames", true); }
            catch (UserError) { }
        }

        // 26. Engines that name the folder after the project or the executable
        if (EngineConfigs.FindGameMakerName(directory) is { } project)
        {
            engine = "GameMaker";
            AddKnown(new("Local", project), "GameMaker のプロジェクト名");
        }
        if (File.Exists(Path.Combine(directory, "libcocos2d.dll")))
        {
            engine = "Cocos2d-x";
            AddKnown(new("Local", exeName), "Cocos2d-x の保存先");
        }
        if (EngineConfigs.FindAirId(directory) is { } air)
        {
            engine = "Adobe AIR";
            AddKnown(new("Roaming", air + "/Local Store"), "Adobe AIR Local Store");
        }

        // 27. Everything else that can be told by its files
        if (engine == "不明" && EngineMarker.Find(directory) is { } marker)
        {
            engine = marker.Engine;
            foreach (string folder in marker.Folders) Add(Path.Combine(directory, folder), marker.Engine, true);
        }

        // Generic save folder names inside the install directory
        foreach (string name in SaveFolderNames) Add(Path.Combine(directory, name), "インストール先の保存フォルダ名");

        // KnownFolders (Documents, SavedGames, Roaming, Local, LocalLow):
        // 1st level, 2nd level (<Brand>/<Title>), and 3rd level under well-known game hubs (My Games, vendor folders, etc.)
        foreach (var item in known.Paths.Where(kv => !kv.Key.StartsWith("ProgramFiles", StringComparison.Ordinal)))
        {
            if (!Directory.Exists(item.Value)) continue;
            foreach (string first in SafeDirectories(item.Value))
            {
                string firstName = Path.GetFileName(first);
                AddByName(first, item.Key + " ");
                if (IsLinkOrUnreadable(first)) continue;

                bool isHub = HubFolderNames.Contains(firstName);
                foreach (string second in SafeDirectories(first))
                {
                    AddByName(second, item.Key + " の 1 段下");
                    if (!isHub || IsLinkOrUnreadable(second)) continue;

                    foreach (string third in SafeDirectories(second))
                        AddByName(third, item.Key + " (" + firstName + ") 内");
                }
            }
        }

        // VirtualStore fallback for older games installed under Program Files
        if (known.Paths.Where(kv => kv.Key.StartsWith("ProgramFiles", StringComparison.Ordinal)).Any(kv => directory.StartsWith(kv.Value.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            string virtualPath = Path.Combine(known.Paths["Local"], "VirtualStore", directory[Path.GetPathRoot(directory)!.Length..]);
            if (Directory.Exists(virtualPath))
            {
                Add(virtualPath, "VirtualStore の対応フォルダ");
                foreach (string name in SaveFolderNames) Add(Path.Combine(virtualPath, name), "VirtualStore の対応先");
            }
        }

        // Fallback for games that write their saves directly next to the executable
        if (!candidates.Values.Any(c => c.HasFiles && !c.BrandFolder) && EngineMarker.LooseSavePattern(directory) is { } loose)
            AddPattern(loose, "実行ファイルと同じフォルダの、セーブらしい名前のファイル");

        return new(identity, engine, candidates.Values.ToArray());
    }

    private static string? DetectUnrealProject(string directory)
    {
        if (Directory.Exists(Path.Combine(directory, "Engine", "Binaries")))
        {
            foreach (string sub in SafeDirectories(directory))
            {
                string name = Path.GetFileName(sub);
                if (!name.Equals("Engine", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(sub, "Content", "Paks")))
                    return name;
            }
        }
        var dirInfo = new DirectoryInfo(directory);
        if (dirInfo.Name.StartsWith("Win", StringComparison.OrdinalIgnoreCase) &&
            dirInfo.Parent is { Name: var bin } && bin.Equals("Binaries", StringComparison.OrdinalIgnoreCase) &&
            dirInfo.Parent.Parent is { } projectDir &&
            projectDir.Parent is { } rootDir && Directory.Exists(Path.Combine(rootDir.FullName, "Engine", "Binaries")))
        {
            return projectDir.Name;
        }
        return null;
    }

    // Read in full here, so an error while listing is caught here too.
    private static string[] SafeDirectories(string path, string pattern = "*")
    {
        try
        {
            return Directory.Exists(path)
                ? Directory.GetDirectories(path, pattern, new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System })
                : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsLinkOrUnreadable(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
    }

    private static readonly string[] SaveFolderNames =
    [
        "save", "saves", "savedata", "save_data", "save data", "savegame", "savegames", "SaveFiles", "sav", "sdata", "UserData", "_storage",
        "セーブ", "セーブデータ", @"data\save", @"data\savedata"
    ];

    // A folder may be called after the title with one of these behind it: "Novel_savedata", "Novel セーブデータ".
    private static readonly HashSet<string> SaveSuffixes = new(StringComparer.Ordinal) { "save", "saves", "savedata", "sav", "savegame", "userdata", "セーブ", "セーブデータ" };

    private static readonly HashSet<string> HubFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "My Games", "FAVORITE", "Nitroplus", "Nitro+", "AliceSoft", "CatSystem2",
        "WillPlus", "ESCUDE", "Godot", "VisualArt's", "Key", "Yuzusoft", "ゆずソフト"
    };

    // Engine executables often carry the engine's name ("Siglus", "TVP(KIRIKIRI)", "nw.js", "cs2") instead of the title,
    // so fall back to the executable name and then the install folders, skipping engine and generic names.
    private static readonly string[] EngineNames =
    [
        "siglus", "kirikiri", "吉里吉里", "tvp(", "nscripter", "onscripter",
        "catsystem", "ethornell", "buriko", "yu-ris", "livemaker", "ren'py",
        "nw.js", "electron", "tyrano", "rpg maker", "rpgmaker", "ツクール", "rgss", "rpg_rt",
        "artemis engine", "majiro script", "entisgls", "willplus", "wolf rpg",
        "godot engine", "light.vn", "reallive", "avg32"
    ];

    private static readonly string[] EngineCompanies =
    [
        "w.dee", "tvp", "kirikiri", "catsystem", "ren'py", "electron", "github", "nw.js", "godot engine"
    ];

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "game", "games", "nw", "nwjs", "krkr", "renpy", "bin", "binaries", "shipping",
        "x64", "x86", "win64", "win32", "windows", "windowsnoeditor", "app", "data",
        "release", "program", "launcher", "system", "files", "pc", "dl",
        "cs2", "bgi", "advhd", "suika", "suika-pro", "lightvn", "reallive", "rpg_rt",
        "start", "startup", "main", "play", "boot", "engine", "malie", "age", "ai5win", "ai6win", "acwin"
    };

    private static readonly HashSet<string> NonBrandParentFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "games", "game", "my games", "program files", "program files (x86)", "users", "public", "desktop",
        "downloads", "documents", "dlsite", "dmm", "fanza", "steam", "common", "temp", "tmp", "install", "app"
    };

    public static bool IsEngineName(string name) => EngineNames.Any(engine => name.Contains(engine, StringComparison.OrdinalIgnoreCase));

    // Whether a name can stand for one title, as opposed to an engine's or a generic file name.
    internal static bool IsTitle(string? name) => UsableName(name);
    private static bool UsableName(string? name) => !string.IsNullOrWhiteSpace(name) && !GenericNames.Contains(name.Trim()) && !IsEngineName(name);

    private static bool UsableCompany(string? company) =>
        !string.IsNullOrWhiteSpace(company) && !EngineCompanies.Any(e => company.Contains(e, StringComparison.OrdinalIgnoreCase));

    // Engines such as SiglusEngine or CatSystem2 ship a generic executable and keep the title's icon as a separate .ico next to it.
    public static string? FindIconFile(string executablePath, string displayName)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(executablePath))!;
        if (!Directory.Exists(directory)) return null;
        var icons = Directory.EnumerateFiles(directory, "*.ico")
            .Where(path => !Path.GetFileName(path).StartsWith("unins", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(path).StartsWith("setup", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] names = [displayName, Path.GetFileName(directory), Path.GetFileNameWithoutExtension(executablePath)];
        string? named = icons.FirstOrDefault(path => names.Any(name => Path.GetFileNameWithoutExtension(path).Equals(name, StringComparison.OrdinalIgnoreCase)));
        if (named is not null) return named;
        string exeBase = Path.GetFileNameWithoutExtension(executablePath);
        return icons.Length == 1 && (IsEngineName(exeBase) || GenericNames.Contains(exeBase)) ? icons[0] : null;
    }

    public static string GuessDisplayName(string? productName, string executablePath)
    {
        if (UsableName(productName)) return productName!.Trim();
        string exeName = Path.GetFileNameWithoutExtension(executablePath);
        if (UsableName(exeName)) return exeName;
        for (var folder = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(executablePath))!); folder.Parent is not null; folder = folder.Parent)
            if (UsableName(folder.Name)) return folder.Name;
        return string.IsNullOrWhiteSpace(productName) ? exeName : productName.Trim();
    }

    private static bool Matches(string folderName, IEnumerable<string?> keys)
    {
        if (string.IsNullOrWhiteSpace(folderName)) return false;
        string normalizedFolder = NormalizeForMatch(folderName);
        foreach (string? candidate in keys)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (folderName.Equals(candidate, StringComparison.OrdinalIgnoreCase)) return true;
            string normCandidate = NormalizeForMatch(candidate);
            if (normCandidate.Length >= 2 && normalizedFolder.StartsWith(normCandidate, StringComparison.Ordinal) &&
                (normalizedFolder.Length == normCandidate.Length || SaveSuffixes.Contains(normalizedFolder[normCandidate.Length..])))
                return true;
        }
        return false;
    }

    // Ren'Py's default save_directory is "<Title>-<unix_timestamp>", e.g. "Novel-1684219012".
    private static bool MatchesRenpyTimestamped(string folderName, GameIdentity identity)
    {
        var match = RenpyTimestampSuffix().Match(folderName);
        if (!match.Success) return false;
        string prefix = match.Groups[1].Value;
        return Matches(prefix, TitleKeys(identity));
    }

    private static IEnumerable<string?> TitleKeys(GameIdentity identity)
    {
        yield return identity.DisplayName;
        if (UsableName(identity.ProductName)) yield return identity.ProductName;
        string? leaf = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(identity.ExecutablePath)));
        if (!string.IsNullOrWhiteSpace(leaf) && !GenericNames.Contains(leaf)) yield return leaf;
        // "SenrenBanka.exe" keeps its saves in "SenrenBanka", whatever the title is in Japanese.
        string exe = Path.GetFileNameWithoutExtension(identity.ExecutablePath);
        if (UsableName(exe)) yield return exe;
    }

    // Names the brand's titles share: the company, and the folder above the install folder (D:\Games\ゆずソフト\千恋＊万花\game.exe -> "ゆずソフト").
    private static IEnumerable<string?> BrandKeys(GameIdentity identity)
    {
        if (UsableCompany(identity.CompanyName)) yield return identity.CompanyName;
        string? parentDir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(identity.ExecutablePath)));
        if (parentDir is null || Path.GetPathRoot(parentDir) == parentDir) yield break;
        string parentName = Path.GetFileName(parentDir);
        bool looksLikeGuid = parentName.Length == 32 && parentName.All(char.IsAsciiHexDigit);
        if (parentName.Length >= 2 && !looksLikeGuid && !NonBrandParentFolders.Contains(parentName) && UsableName(parentName))
            yield return parentName;
    }

    // Normalizes full-width ASCII to half-width and strips decorative punctuation/whitespace so "千恋*万花" matches "千恋＊万花".
    internal static string NormalizeForMatch(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.Trim())
        {
            char mapped = c is >= '！' and <= '～' ? (char)(c - 0xFEE0) : c == '　' ? ' ' : c;
            if (char.IsLetterOrDigit(mapped)) sb.Append(char.ToLowerInvariant(mapped));
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^(.+)-\d{6,14}$")]
    private static partial Regex RenpyTimestampSuffix();
}

public static class SaveLocationValidator
{
    // A pattern covers only the files directly in its folder, so a whole folder below it shares nothing with it
    // (a game folder's "*.sav" and its "savedata"). Every other nesting, and two patterns in one folder, is refused.
    public static bool Conflicts(string path, string? pattern, string otherPath, string? otherPattern) =>
        PathSafety.Overlaps(path, otherPath) && !IsFolderBelowPattern(path, pattern, otherPath, otherPattern) &&
        !IsFolderBelowPattern(otherPath, otherPattern, path, pattern);
    private static bool IsFolderBelowPattern(string folder, string? folderPattern, string parent, string? parentPattern) =>
        folderPattern is null && parentPattern is not null &&
        Path.GetFullPath(folder).StartsWith(Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
        !Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    public static void Validate(SaveLocation[] selected, IEnumerable<LocalGame> registered)
    {
        if (selected.Length == 0) throw new UserError("保存先を 1 つ以上選んでください。");
        if (selected.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selected.Length) throw new UserError("保存先 ID が重複しています。");
        for (int i = 0; i < selected.Length; i++)
        {
            string path = Path.GetFullPath(selected[i].Path);
            if (Path.GetPathRoot(path)!.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new UserError("ドライブ全体は保存先にできません。");
            if (File.Exists(path)) throw new UserError("保存先にはフォルダを指定してください。");
            PathSafety.NoLinks(path);
            if (selected.Take(i).Concat(registered.SelectMany(g => g.Locations)).Any(s => Conflicts(path, selected[i].Pattern, s.Path, s.Pattern))) throw new UserError("保存先が他の保存先と重複または入れ子になっています。");
            long total = 0;
            // A pattern location lives in the game's own folder, so only the matching files are checked, never the game files around them.
            bool whole = selected[i].Pattern is null;
            foreach (string file in SaveFiles.Enumerate(selected[i] with { Path = path }))
            {
                if (whole && SaveFiles.GameArchives.Contains(Path.GetExtension(file))) throw new UserError("実行ファイルやゲームのアーカイブを含むフォルダは登録できません。");
                total += new FileInfo(file).Length;
                if (total > SaveArchive.MaxFolderBytes) throw new UserError("保存先が 1 GB を超えています。");
            }
        }
    }
}
