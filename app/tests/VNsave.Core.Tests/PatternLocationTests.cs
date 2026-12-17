using System.Text.Json;

namespace VNsave.Core.Tests;

public sealed class PatternLocationTests
{
    private const string Pattern = "edicius_*.sav";

    [Theory]
    [InlineData("edicius_*.sav", true)]
    [InlineData("*.sav", true)]
    [InlineData("save??.dat", true)]
    [InlineData("gloval.sav;kidoku.dat;save*.dat", true)]
    [InlineData("kidoku.dat", true)]
    [InlineData("config.ini", true)]
    [InlineData("*.dat", false)] // nscript.dat
    [InlineData("*.txt", false)] // 0.txt, Seen.txt
    [InlineData("?ameexe.ini", false)]
    [InlineData("*.sav;*.json", false)]
    [InlineData("*.sav;*.exe", false)]
    [InlineData("*.sav;", false)]
    [InlineData("*.pfs", false)]
    [InlineData("*.rgss3a", false)]
    [InlineData("*", false)]
    [InlineData("*.*", false)]
    [InlineData("*.exe", false)]
    [InlineData("*.DLL", false)]
    [InlineData("*.asar", false)]
    [InlineData("*.s?v", false)]
    [InlineData("data", false)]
    [InlineData("sub/*.sav", false)]
    [InlineData("..\\*.sav", false)]
    [InlineData("", false)]
    public void PatternsThatCouldSelectGameFilesAreRejected(string pattern, bool valid)
    {
        if (valid) SaveFiles.ValidatePattern(pattern);
        else Assert.Throws<UserError>(() => SaveFiles.ValidatePattern(pattern));
    }

    [Fact]
    public void MatchingIsTopLevelOnly()
    {
        using var directory = new TempDirectory();
        string game = GameFolder(directory, "pc1", "flags", "slots");
        Assert.Equal(["edicius_sf.sav", "edicius_tyrano_data.sav"], SaveFiles.Matching(game, Pattern).Select(Path.GetFileName));
    }

    [Fact]
    public async Task SnapshotHoldsOnlyTheMatchingSaves()
    {
        using var directory = new TempDirectory();
        var game = Game(directory, GameFolder(directory, "pc1", "flags", "slots"), Guid.NewGuid().ToString("N"));
        var state = await SaveArchive.ScanAsync(game.Locations);
        Assert.Equal(["save1/edicius_sf.sav", "save1/edicius_tyrano_data.sav"], state.Files.Select(f => f.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyReplacesOnlyMatchingFilesAndNeverTouchesTheGame(bool fail)
    {
        using var directory = new TempDirectory();
        using var handler = new FakeDropboxHandler(); using var http = new HttpClient(handler);
        string id = Guid.NewGuid().ToString("N");
        var source = Game(directory, GameFolder(directory, "pc1", "flags v2", "slots v2"), id);
        var sourceRepository = new LocalRepository(directory.File("app1")); sourceRepository.Library.Games.Add(source);
        var pending = (await new SnapshotStore(new(http, new FakeTokens(), new()), sourceRepository, "account").CreateAsync(source))!;
        var manifest = await JsonFormat.ReadAsync<SaveManifest>(Path.Combine(pending.Directory, "manifest.json"));

        string target = GameFolder(directory, "pc2", "flags v1", null);
        File.WriteAllText(Path.Combine(target, "edicius_old.sav"), "stale save");
        var game = Game(directory, target, id);
        var repository = new LocalRepository(directory.File("app2")); repository.Library.Games.Add(game);
        var before = GameFiles(target);
        var original = await SaveArchive.ScanAsync(game.Locations);

        var applier = new SaveApplier(repository, _ => false, (_, _) => Task.CompletedTask, _ => { if (fail) throw new IOException("injected failure"); });
        Task Apply() => applier.ApplyAsync(game, pending.Publication.Complete, Path.Combine(pending.Directory, "save.zip"), manifest, () => Task.CompletedTask);
        if (fail) await Assert.ThrowsAsync<UserError>(Apply); else await Apply();

        Assert.Equal(before, GameFiles(target)); // Executable, archives, other files and subfolders are byte-for-byte unchanged.
        if (fail)
            Assert.Equal(original.ContentHash, (await SaveArchive.ScanAsync(game.Locations)).ContentHash);
        else
        {
            Assert.Equal("flags v2", File.ReadAllText(Path.Combine(target, "edicius_sf.sav")));
            Assert.Equal("slots v2", File.ReadAllText(Path.Combine(target, "edicius_tyrano_data.sav")));
            Assert.False(File.Exists(Path.Combine(target, "edicius_old.sav"))); // A matching save the generation does not have is removed.
        }
    }

    [Fact]
    public void ValidatorAcceptsAPatternInTheGameFolderButNotTheWholeFolder()
    {
        using var directory = new TempDirectory();
        string game = GameFolder(directory, "pc1", "flags", "slots");
        SaveLocationValidator.Validate([new("save1", game, Pattern)], []);
        Assert.Throws<UserError>(() => SaveLocationValidator.Validate([new("save1", game)], []));
        Assert.Throws<UserError>(() => SaveLocationValidator.Validate([new("save1", game, "*.exe")], []));
    }

    [Theory]
    [InlineData("", Pattern, "savedata", null, true)] // Saves beside the game and its save folder share no file.
    [InlineData("savedata", null, "", Pattern, true)]
    [InlineData("", null, "savedata", null, false)]
    [InlineData("savedata", null, "savedata", "*.sav", false)]
    [InlineData("", Pattern, "", "*.dat2", false)]
    [InlineData("", null, "savedata", "*.sav", false)] // The whole parent contains the pattern's files.
    [InlineData("", Pattern, "savedata", "*.sav", false)]
    public void OnlyAFolderBelowAPatternMayBeSelectedWithIt(string first, string? firstPattern, string second, string? secondPattern, bool allowed)
    {
        string root = Path.Combine(Path.GetTempPath(), "game");
        Assert.Equal(!allowed, SaveLocationValidator.Conflicts(Path.Combine(root, first), firstPattern, Path.Combine(root, second), secondPattern));
        Assert.Equal(!allowed, SaveLocationValidator.Conflicts(Path.Combine(root, second), secondPattern, Path.Combine(root, first), firstPattern));
    }

    [Fact]
    public async Task APatternAndTheFolderBelowItAreAppliedSeparately()
    {
        using var directory = new TempDirectory(); using var handler = new FakeDropboxHandler(); using var http = new HttpClient(handler);
        var client = new DropboxClient(http, new FakeTokens(), new()); string id = Guid.NewGuid().ToString("N");
        LocalGame Both(string name, string flags, string slot)
        {
            string install = GameFolder(directory, name, flags, null); Directory.CreateDirectory(Path.Combine(install, "savedata"));
            File.WriteAllText(Path.Combine(install, "savedata", "slot.sav"), slot);
            var single = Game(directory, install, id);
            return single with { Definition = single.Definition with { Locations = [.. single.Definition.Locations, new("save2", "Install", "savedata")] },
                Locations = [.. single.Locations, new("save2", Path.Combine(install, "savedata"))] };
        }
        SyncService Service(string app, LocalGame game)
        {
            var repository = new LocalRepository(directory.File(app)); repository.Library.Games.Add(game);
            return new(client, repository, new CloudCatalog(client), new SnapshotStore(client, repository, "account"), new FakeGameProcess(), new(repository.Root, new()));
        }
        var first = Both("pc1", "flags v2", "slot v2"); var second = Both("pc2", "flags v1", "slot v1");
        File.WriteAllText(Path.Combine(second.WorkingDirectory, "savedata", "stale.sav"), "stale");
        SaveLocationValidator.Validate(first.Locations, []);
        var before = GameFiles(second.WorkingDirectory).Where(f => !f.Key.StartsWith("savedata", StringComparison.Ordinal)).ToArray();
        await Service("app1", first).UploadAsync(first);
        await Service("app2", second).DownloadAsync(second);
        Assert.Equal("flags v2", File.ReadAllText(Path.Combine(second.WorkingDirectory, "edicius_sf.sav")));
        Assert.Equal("slot v2", File.ReadAllText(Path.Combine(second.WorkingDirectory, "savedata", "slot.sav")));
        Assert.False(File.Exists(Path.Combine(second.WorkingDirectory, "savedata", "stale.sav")));
        Assert.Equal(before, GameFiles(second.WorkingDirectory).Where(f => !f.Key.StartsWith("savedata", StringComparison.Ordinal)).ToArray());
    }

    [Theory]
    [InlineData("script.rpyc", false)] // A Ren'Py game folder with loose compiled scripts.
    [InlineData("scene.int", false)]
    [InlineData("save01.bin", true)] // Saves may use .bin, which only a pattern refuses.
    public void WholeFoldersWithEngineFilesAreRejected(string file, bool valid)
    {
        using var directory = new TempDirectory();
        string folder = directory.File("saves"); Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, file), "data");
        if (valid) SaveLocationValidator.Validate([new("save1", folder)], []);
        else Assert.Throws<UserError>(() => SaveLocationValidator.Validate([new("save1", folder)], []));
    }

    [Fact]
    public void InstallFolderPatternResolvesOnAnotherPc()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        string install = GameFolder(directory, "pc1", "flags", "slots");
        var definition = known.Describe("save1", install, install, Pattern);
        Assert.Equal(("Install", "", Pattern), (definition.Base, definition.RelativePath, definition.Pattern));
        string other = directory.File("pc2-install");
        Assert.Equal(Path.GetFullPath(other), known.Resolve(definition, other));
        Assert.Null(known.Describe("save1", directory.File("pc1-saves"), install).Pattern); // Folder locations stay as before.
    }

    [Fact]
    public void FolderLocationsAreWrittenAsBeforeAndUnknownFieldsAreIgnored()
    {
        string folder = JsonSerializer.Serialize(new SaveLocation("save1", "C:\\saves"), JsonFormat.Options);
        Assert.DoesNotContain("pattern", folder);
        var restored = JsonSerializer.Deserialize<LocationDefinition>(
            JsonSerializer.Serialize(new LocationDefinition("save1", "Install", "", Pattern), JsonFormat.Options), JsonFormat.Options)!;
        Assert.Equal(Pattern, restored.Pattern);
        var future = JsonSerializer.Deserialize<LocationDefinition>("{\"id\":\"save1\",\"base\":\"Documents\",\"relative_path\":\"a\",\"added_later\":1}", JsonFormat.Options)!;
        Assert.Equal(("Documents", "a", (string?)null), (future.Base, future.RelativePath, future.Pattern));
    }

    [Fact]
    public void TyranoFileModeSuggestsTheProjectPatternAndTitle()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        string game = GameFolder(directory, "pc1", "flags", "slots");
        WriteConfig(game, ";;セーブデータの保存方法", ";configSave=file", ";System.title=望却のエディシウス", ";projectID=edicius");
        var result = new GameDetector(known).Detect(Path.Combine(game, "edicius.exe"));
        Assert.Equal("TyranoScript", result.Engine);
        Assert.Equal("望却のエディシウス", result.Identity.DisplayName);
        var candidate = Assert.Single(result.Candidates, c => c.Pattern is not null);
        Assert.Equal((Path.GetFullPath(game), Pattern, 2), (candidate.Path, candidate.Pattern, candidate.FileCount));
        Assert.EndsWith("edicius_*.sav", candidate.DisplayPath, StringComparison.Ordinal);
    }

    [Fact]
    public void TyranoBrowserStorageIsReportedAndNotSuggested()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        string game = GameFolder(directory, "pc1", null, null);
        WriteConfig(game, ";configSave=webstorage", ";projectID=edicius");
        var result = new GameDetector(known).Detect(Path.Combine(game, "edicius.exe"));
        Assert.Contains("未対応", result.Engine, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Candidates, c => c.Pattern is not null);
    }

    [Fact]
    public void SavesNextToAnElectronExecutableAreSuggestedWithoutConfig()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        string game = GameFolder(directory, "pc1", "flags", null);
        var result = new GameDetector(known).Detect(Path.Combine(game, "edicius.exe"));
        Assert.Equal("*.sav", Assert.Single(result.Candidates, c => c.Pattern is not null).Pattern);
    }

    [Fact]
    public void ConfigParsingIgnoresCommentsAndOddProjectIds()
    {
        Assert.Equal(new TyranoConfig(true, null, null), Tyrano.Parse([";;configSave=webstorage", "; configSave = file ", ";projectID=名前"]));
        Assert.False(Tyrano.Parse([";projectID=abc"]).SavesToFile); // TyranoScript's default is webstorage.
    }

    [Fact]
    public void TyranoPackedInsideAsarArchiveIsDetectedWithoutUnpackedFiles()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        string game = directory.File("asar-game"); Directory.CreateDirectory(Path.Combine(game, "resources"));
        File.WriteAllText(Path.Combine(game, "novel.exe"), "exe");
        File.WriteAllText(Path.Combine(game, "hana_sf.sav"), "flags");
        byte[] configBytes = System.Text.Encoding.UTF8.GetBytes(";System.title=花びらの記憶\n;projectID=hana\n;configSave=file\n");
        string headerJson = "{\"files\":{\"data\":{\"files\":{\"system\":{\"files\":{\"Config.tjs\":{\"size\":" + configBytes.Length + ",\"offset\":\"0\"}}}}}}}";
        byte[] jsonBytes = System.Text.Encoding.UTF8.GetBytes(headerJson);
        int paddedJson = (jsonBytes.Length + 3) & ~3;
        uint headerPickleSize = (uint)(8 + paddedJson);
        using (var asar = File.Create(Path.Combine(game, "resources", "app.asar")))
        using (var bw = new BinaryWriter(asar))
        {
            bw.Write((uint)4);
            bw.Write(headerPickleSize);
            bw.Write((uint)(4 + paddedJson));
            bw.Write((uint)jsonBytes.Length);
            bw.Write(jsonBytes);
            for (int pad = jsonBytes.Length; pad < paddedJson; pad++) bw.Write((byte)0);
            bw.Write(configBytes);
        }

        var result = new GameDetector(known).Detect(Path.Combine(game, "novel.exe"));
        Assert.Equal("TyranoScript", result.Engine);
        Assert.Equal("花びらの記憶", result.Identity.DisplayName);
        var pat = Assert.Single(result.Candidates, c => c.Pattern is not null);
        Assert.Equal(("hana_*.sav", 1), (pat.Pattern, pat.FileCount));
    }

    // An Electron TyranoScript game folder like D:\望却のエディシウス, with game files around the saves.
    private static string GameFolder(TempDirectory directory, string name, string? flags, string? slots)
    {
        string game = directory.File(name); Directory.CreateDirectory(Path.Combine(game, "resources", "app_unpacked", "data"));
        Directory.CreateDirectory(Path.Combine(game, "sub"));
        File.WriteAllText(Path.Combine(game, "edicius.exe"), "game executable " + name);
        File.WriteAllText(Path.Combine(game, "resources", "app.asar"), "game archive " + name);
        File.WriteAllText(Path.Combine(game, "readme.txt"), "readme " + name);
        File.WriteAllText(Path.Combine(game, "sub", "edicius_nested.sav"), "nested, not a save location " + name);
        if (flags is not null) File.WriteAllText(Path.Combine(game, "edicius_sf.sav"), flags);
        if (slots is not null) File.WriteAllText(Path.Combine(game, "edicius_tyrano_data.sav"), slots);
        return game;
    }

    private static void WriteConfig(string game, params string[] lines)
    {
        string system = Path.Combine(game, "resources", "app_unpacked", "data", "system"); Directory.CreateDirectory(system);
        File.WriteAllLines(Path.Combine(system, "Config.tjs"), lines);
    }

    private static LocalGame Game(TempDirectory directory, string install, string id) => new()
    {
        Definition = new(id, "望却のエディシウス", "edicius.exe", "", "TyranoScript", [new("save1", "Install", "", Pattern)]),
        ExecutablePath = Path.Combine(install, "edicius.exe"), WorkingDirectory = install, Locations = [new("save1", install, Pattern)]
    };

    // Every file in the game folder that is not a matching top-level save, with its content.
    private static Dictionary<string, string> GameFiles(string game) => Directory.EnumerateFiles(game, "*", SearchOption.AllDirectories)
        .Where(path => !(Path.GetDirectoryName(path) == game && SaveFiles.Matches(Pattern, Path.GetFileName(path))))
        .ToDictionary(path => Path.GetRelativePath(game, path), File.ReadAllText);
}
