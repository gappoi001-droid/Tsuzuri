namespace VNsave.Core.Tests;

public sealed class DetectionTests
{
    [Theory]
    [InlineData("data.xp3", "吉里吉里", "savedata")]
    [InlineData("archive/data.xp3", "吉里吉里", "savedata")]
    [InlineData("Scene.pck", "SiglusEngine", "savedata")]
    [InlineData("Gameexe.dat", "SiglusEngine", "savedata")]
    [InlineData("BGI.gdb", "BGI / Ethornell", "save")]
    [InlineData("sysgrp.arc", "BGI / Ethornell", "save")]
    [InlineData("root.pfs", "Artemis Engine", "save")]
    [InlineData("ysbin/yscfg.ybn", "YU-RIS", "save")]
    [InlineData("pac/data.ypf", "YU-RIS", "save")]
    [InlineData("GameData/data0.pack", "QLIE", "SaveData")]
    [InlineData("Rio.arc|Script.arc", "AdvHD (WillPlus)", "SaveData")]
    [InlineData("game.hcb", "FVP (FAVORITE)", "save")]
    [InlineData("data1.cpz", "CMVS", "savedata")]
    [InlineData("boot.npa", "Nitroplus", "savedata")]
    [InlineData("script.mjo", "Majiro", "savedata")]
    [InlineData("data/archive.noa", "EntisGLS", "save")]
    [InlineData("script.fa", "Escude", "save")]
    [InlineData("live.dll", "LiveMaker", "save")]
    [InlineData("conf/config.txt|txt/init.txt", "Suika2", "sav")]
    [InlineData("Data/Scripts/main.txt", "Light.vn", "Save")]
    [InlineData("Data.wolf", "WOLF RPGエディター", "Save")]
    [InlineData("www/js/rpg_core.js", "RPG ツクール MV", "www/save")]
    [InlineData("js/rmmz_core.js", "RPG ツクール MZ", "save")]
    public void EngineRulesSuggestExpectedPaths(string markers, string engine, string save)
    {
        using var directory = new TempDirectory(); var game = Fixtures.Game(directory); var known = Fixtures.Known(directory);
        string install = Path.GetDirectoryName(game.ExecutablePath)!;
        foreach (string marker in markers.Split('|'))
        {
            string path = Path.Combine(install, marker.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, [0]);
        }
        var result = new GameDetector(known).Detect(new GameIdentity(game.ExecutablePath, "Novel", "Novel", "Company"));
        Assert.Equal(engine, result.Engine);
        Assert.Contains(result.Candidates, c => c.Path.Equals(Path.Combine(install, save.Replace('/', Path.DirectorySeparatorChar)), StringComparison.OrdinalIgnoreCase));
    }
    [Fact]
    public void RenpySuggestsBothLocationsAndUnityReadsAppInfo()
    {
        using var directory = new TempDirectory(); var game = Fixtures.Game(directory); var known = Fixtures.Known(directory);
        string install = Path.GetDirectoryName(game.ExecutablePath)!;
        Directory.CreateDirectory(Path.Combine(install, "renpy")); Directory.CreateDirectory(Path.Combine(install, "game"));
        File.WriteAllText(Path.Combine(install, "game", "options.rpy"), "define config.save_directory = 'Novel-1234'");
        var detector = new GameDetector(known); var identity = new GameIdentity(game.ExecutablePath, "Novel", "Novel", "Company");
        var renpy = detector.Detect(identity);
        Assert.Equal("Ren'Py", renpy.Engine);
        Assert.Contains(renpy.Candidates, c => c.Path == Path.Combine(known.Paths["Roaming"], "RenPy", "Novel-1234"));
        Assert.Contains(renpy.Candidates, c => c.Path == Path.Combine(install, "game", "saves"));
        File.WriteAllBytes(Path.Combine(install, "UnityPlayer.dll"), [0]);
        Directory.CreateDirectory(Path.Combine(install, "game_Data")); File.WriteAllLines(Path.Combine(install, "game_Data", "app.info"), ["Company", "Novel"]);
        Assert.Contains(detector.Detect(identity).Candidates, c => c.Path == Path.Combine(known.Paths["LocalLow"], "Company", "Novel"));
    }
    [Fact]
    public void NameRulesIncludeKnownFoldersAndLocationsResolveOnSecondPc()
    {
        using var directory = new TempDirectory(); var game = Fixtures.Game(directory); var known = Fixtures.Known(directory);
        string path = Path.Combine(known.Paths["Documents"], "Company", "Novel"); Directory.CreateDirectory(path);
        var result = new GameDetector(known).Detect(new GameIdentity(game.ExecutablePath, "Novel", "Novel", "Company"));
        Assert.Contains(result.Candidates, c => c.Path == path && c.Reason.Contains("1 段下", StringComparison.Ordinal));
        var definition = known.Describe("save1", path, game.WorkingDirectory);
        Assert.Equal("Documents", definition.Base);
        Assert.Equal(path, known.Resolve(definition, directory.File("another-install")));
        Assert.Null(known.Resolve(new("save2", "Manual", ""), game.WorkingDirectory));
    }
    [Theory]
    [InlineData("game.exe")]
    [InlineData("engine.dll")]
    [InlineData("data.xp3")]
    [InlineData("Scene.pck")]
    [InlineData("game.arc")]
    public void GameFilesCannotBeSaveLocations(string name)
    {
        using var directory = new TempDirectory(); var game = Fixtures.Game(directory);
        File.WriteAllBytes(Path.Combine(game.Locations[0].Path, name), [0]);
        Assert.Throws<UserError>(() => SaveLocationValidator.Validate(game.Locations, []));
    }
    [Fact]
    public void OverlapsAndFoldersLargerThanOneGbAreRejected()
    {
        using var directory = new TempDirectory(); var game = Fixtures.Game(directory);
        Assert.Throws<UserError>(() => SaveLocationValidator.Validate(game.Locations, [game]));
        Assert.Throws<UserError>(() => SaveLocationValidator.Validate([new("second", Path.Combine(game.Locations[0].Path, "nested"))], [game]));
        string huge = Path.Combine(game.Locations[0].Path, "large.sav");
        using (var file = new FileStream(huge, FileMode.CreateNew)) file.SetLength(SaveArchive.MaxFolderBytes + 1);
        Assert.Throws<UserError>(() => SaveLocationValidator.Validate(game.Locations, []));
    }
    [Theory]
    [InlineData("Siglus", "key/anemoi/SiglusEngine.exe", "anemoi")]
    [InlineData("TVP(KIRIKIRI) Z", "Brand/Novel/Novel.exe", "Novel")]
    [InlineData("nw.js", "Brand/Title/nw.exe", "Title")]
    [InlineData("", "Brand/MyNovel/game/Game.exe", "MyNovel")]
    [InlineData("Novel Title", "Brand/Folder/SiglusEngine.exe", "Novel Title")]
    public void DisplayNameSkipsEngineAndGenericNames(string product, string relative, string expected)
    {
        string exe = Path.Combine(Path.GetTempPath(), "VNsave.Name", relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal(expected, GameDetector.GuessDisplayName(product, exe));
    }
    [Theory]
    [InlineData("anemoi", "SiglusEngine.exe", new[] { "anemoi.ico" }, "anemoi.ico")]
    [InlineData("Novel", "SiglusEngine.exe", new[] { "title.ico" }, "title.ico")]
    [InlineData("Novel", "Novel.exe", new[] { "Novel.ico", "other.ico" }, "Novel.ico")]
    [InlineData("Novel", "Novel.exe", new[] { "title.ico" }, null)]
    [InlineData("Novel", "SiglusEngine.exe", new[] { "unins000.ico" }, null)]
    [InlineData("Novel", "SiglusEngine.exe", new[] { "a.ico", "b.ico" }, null)]
    public void SeparateIconFilesArePreferredForEngineExecutables(string folder, string exe, string[] icons, string? expected)
    {
        using var directory = new TempDirectory();
        string install = directory.File(folder); Directory.CreateDirectory(install);
        File.WriteAllBytes(Path.Combine(install, exe), [0]);
        foreach (string icon in icons) File.WriteAllBytes(Path.Combine(install, icon), [0]);
        string? found = GameDetector.FindIconFile(Path.Combine(install, exe), folder);
        Assert.Equal(expected, found is null ? null : Path.GetFileName(found));
    }
    [Fact]
    public void CandidatesReportMissingEmptyAndFileDetails()
    {
        using var directory = new TempDirectory();
        Assert.False(SaveCandidate.Inspect(directory.File("missing"), "rule").Exists);
        Assert.Contains("未作成", SaveCandidate.Inspect(directory.File("missing"), "rule").ToString(), StringComparison.Ordinal);
        string empty = directory.File("empty"); Directory.CreateDirectory(empty);
        var emptyCandidate = SaveCandidate.Inspect(empty, "rule");
        Assert.True(emptyCandidate.Exists); Assert.False(emptyCandidate.HasFiles); Assert.Contains("空", emptyCandidate.ToString(), StringComparison.Ordinal);
        string saves = directory.File("saves/savedata"); Directory.CreateDirectory(saves);
        File.WriteAllBytes(Path.Combine(saves, "0000.sav"), [1]); File.WriteAllBytes(Path.Combine(saves, "read.sav"), [2]);
        var latest = new DateTime(2026, 10, 5, 3, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(saves, "read.sav"), latest);
        File.SetLastWriteTimeUtc(Path.Combine(saves, "0000.sav"), latest.AddMonths(-5));
        var filled = SaveCandidate.Inspect(directory.File("saves"), "rule");
        Assert.Equal(2, filled.FileCount);
        Assert.Equal(new DateTimeOffset(latest), filled.LastWriteUtc);
        Assert.Contains("2 ファイル、最終更新", filled.ToString(), StringComparison.Ordinal);
    }
    [Fact]
    public void EngineGuessIsMarkedMissingWhileRealSavesHaveFiles()
    {
        using var directory = new TempDirectory(); var game = Fixtures.Game(directory); var known = Fixtures.Known(directory);
        string install = Path.GetDirectoryName(game.ExecutablePath)!;
        File.WriteAllBytes(Path.Combine(install, "Scene.pck"), [0]);
        string real = Path.Combine(known.Paths["Documents"], "Company", "Novel", "savedata"); Directory.CreateDirectory(real);
        File.WriteAllBytes(Path.Combine(real, "global.sav"), [0]);
        var result = new GameDetector(known).Detect(new GameIdentity(game.ExecutablePath, "Novel", "Novel", "Company"));
        var guess = Assert.Single(result.Candidates, c => c.Path == Path.Combine(install, "savedata"));
        Assert.False(guess.Exists);
        Assert.Contains(result.Candidates, c => c.Path == Path.GetDirectoryName(real) && c.HasFiles);
    }
    [Theory]
    [InlineData("")] // Matched by the folder above the install folder.
    [InlineData("key")] // Matched by the company name.
    public void ABrandFolderIsOfferedButNotPreselected(string company)
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory); var detector = new GameDetector(known);
        string install = directory.File(company.Length == 0 ? "key/Summer Pockets" : "Summer Pockets"); Directory.CreateDirectory(install);
        string exe = Path.Combine(install, "SiglusEngine.exe"); File.WriteAllBytes(exe, [0]); File.WriteAllBytes(Path.Combine(install, "Scene.pck"), [0]);
        string brand = Path.Combine(known.Paths["Documents"], "key"), other = Path.Combine(brand, "anemoi"), own = Path.Combine(brand, "Summer Pockets");
        Directory.CreateDirectory(other); File.WriteAllBytes(Path.Combine(other, "save.sav"), [1]);
        var identity = new GameIdentity(exe, "Summer Pockets", "Siglus", company);

        // Only another title's saves are there: the folder is listed with its files, and nothing is checked.
        var before = detector.Detect(identity);
        var candidate = Assert.Single(before.Candidates, c => c.Path == brand);
        Assert.True(candidate.HasFiles); Assert.True(candidate.BrandFolder);
        Assert.DoesNotContain(before.Candidates, before.IsPreselected);

        // The title's own folder is checked, and the brand's still is not.
        Directory.CreateDirectory(own); File.WriteAllBytes(Path.Combine(own, "save.sav"), [2]);
        var after = detector.Detect(identity);
        Assert.Equal(own, Assert.Single(after.Candidates, after.IsPreselected).Path);
    }
    [Fact]
    public void ABrandFolderBelowDoesNotUncheckTheTitlesFolder()
    {
        SaveCandidate title = new(@"D:\saves\Novel", "", FileCount: 2), brand = new(@"D:\saves\Novel\Company", "", FileCount: 1, BrandFolder: true), save = new(@"D:\saves\Novel\savedata", "", FileCount: 1);
        var identity = new GameIdentity(@"D:\games\Novel\Novel.exe", "Novel", "Novel", "Company");
        var result = new DetectionResult(identity, "", [title, brand]);
        Assert.True(result.IsPreselected(title)); Assert.False(result.IsPreselected(brand));
        result = new(identity, "", [title, brand, save]); // The deepest folder that is the title's own.
        Assert.False(result.IsPreselected(title)); Assert.True(result.IsPreselected(save));
    }
    [Fact]
    public void SteamInstallationIsRejected()
    {
        using var directory = new TempDirectory(); string path = directory.File("steamapps/common/Novel/game.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, [0]);
        Assert.Throws<UserError>(() => GameDetector.ValidateExecutable(path));
    }

    [Fact]
    public void ShiftJisEngineConfigsResolveTitlesAndSaveLocations()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var sjis = System.Text.Encoding.GetEncoding(932);
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        var detector = new GameDetector(known);

        // 1. KiriKiri Config.tjs in Shift-JIS pointing to System.personalPath
        string krkr = directory.File("krkr"); Directory.CreateDirectory(Path.Combine(krkr, "data", "system"));
        File.WriteAllBytes(Path.Combine(krkr, "game.exe"), [0]);
        File.WriteAllBytes(Path.Combine(krkr, "data.xp3"), [0]);
        File.WriteAllBytes(Path.Combine(krkr, "data", "system", "Config.tjs"),
            sjis.GetBytes(";System.title = \"星の詩\";\r\n;saveDataLocation = System.personalPath + \"Brand\\\\星の詩\";\r\n"));
        var krkrResult = detector.Detect(Path.Combine(krkr, "game.exe"));
        Assert.Equal("吉里吉里", krkrResult.Engine);
        Assert.Equal("星の詩", krkrResult.Identity.DisplayName);
        Assert.Contains(krkrResult.Candidates, c => c.Path == Path.Combine(known.Paths["Documents"], "Brand", "星の詩"));

        // 2. CatSystem2 startup.xml with vcode and Japanese title
        string cs2 = directory.File("cs2"); Directory.CreateDirectory(Path.Combine(cs2, "config"));
        File.WriteAllBytes(Path.Combine(cs2, "cs2.exe"), [0]);
        File.WriteAllBytes(Path.Combine(cs2, "scene.int"), [0]);
        File.WriteAllBytes(Path.Combine(cs2, "config", "startup.xml"),
            sjis.GetBytes("<?xml version=\"1.0\" encoding=\"Shift_JIS\"?><config><title>蒼い記憶</title><vender>WindBrand</vender><vcode>AOI_01</vcode></config>"));
        var cs2Result = detector.Detect(Path.Combine(cs2, "cs2.exe"));
        Assert.Equal("CatSystem2", cs2Result.Engine);
        Assert.Equal("蒼い記憶", cs2Result.Identity.DisplayName);
        Assert.Contains(cs2Result.Candidates, c => c.Path == Path.Combine(cs2, "save"));

        // 3. RealLive Gameexe.ini & AliceSoft System40.ini
        string rl = directory.File("reallive"); Directory.CreateDirectory(rl);
        File.WriteAllBytes(Path.Combine(rl, "RealLive.exe"), [0]);
        File.WriteAllBytes(Path.Combine(rl, "Seen.txt"), [0]);
        File.WriteAllBytes(Path.Combine(rl, "Gameexe.ini"), sjis.GetBytes("#CAPTION=\"夏影\"\r\n#SAVEDIR=\"SAVEDATA_CUSTOM\"\r\n"));
        var rlResult = detector.Detect(Path.Combine(rl, "RealLive.exe"));
        Assert.Equal("RealLive", rlResult.Engine);
        Assert.Equal("夏影", rlResult.Identity.DisplayName);
        Assert.Contains(rlResult.Candidates, c => c.Path == Path.Combine(rl, "SAVEDATA_CUSTOM"));

        string sys4 = directory.File("alicesoft"); Directory.CreateDirectory(sys4);
        File.WriteAllBytes(Path.Combine(sys4, "Game.exe"), [0]);
        File.WriteAllBytes(Path.Combine(sys4, "System40.ini"), sjis.GetBytes("GameName = \"ランステスト\"\r\nSaveFolderName = \"SaveData\"\r\n"));
        var sys4Result = detector.Detect(Path.Combine(sys4, "Game.exe"));
        Assert.Equal("System4 (AliceSoft)", sys4Result.Engine);
        Assert.Equal("ランステスト", sys4Result.Identity.DisplayName);
        Assert.Contains(sys4Result.Candidates, c => c.Path == Path.Combine(sys4, "SaveData"));
    }

    [Fact]
    public void RenpyRpycAndTimestampFoldersAndGodotAndUnrealAreDetected()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        var detector = new GameDetector(known);

        // Packaged Ren'Py without .rpy, with compiled .rpyc and timestamped folder in Roaming\RenPy
        string renpy = directory.File("MyRenpyGame"); Directory.CreateDirectory(Path.Combine(renpy, "game"));
        File.WriteAllBytes(Path.Combine(renpy, "MyRenpyGame.exe"), [0]);
        File.WriteAllBytes(Path.Combine(renpy, "game", "archive.rpa"), [0]);
        string tsSave = Path.Combine(known.Paths["Roaming"], "RenPy", "MyRenpyGame-1689900123");
        Directory.CreateDirectory(tsSave);
        File.WriteAllBytes(Path.Combine(tsSave, "1-1-LT1.save"), [1]);
        var renpyRes = detector.Detect(Path.Combine(renpy, "MyRenpyGame.exe"));
        Assert.Equal("Ren'Py", renpyRes.Engine);
        Assert.Contains(renpyRes.Candidates, c => c.Path == tsSave && c.HasFiles);

        // Compiled options.rpyc (RENPY RPC2 zlib slot 1)
        string renpyRpyc = directory.File("RpycGame"); Directory.CreateDirectory(Path.Combine(renpyRpyc, "game"));
        File.WriteAllBytes(Path.Combine(renpyRpyc, "RpycGame.exe"), [0]);
        byte[] rawPickle = System.Text.Encoding.UTF8.GetBytes("...config.save_directory = 'CustomRpycSave-998877'...");
        using (var ms = new MemoryStream())
        {
            using (var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                z.Write(rawPickle);
            byte[] compressed = ms.ToArray();
            using var rpyc = File.Create(Path.Combine(renpyRpyc, "game", "options.rpyc"));
            using var bw = new BinaryWriter(rpyc);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RENPY RPC2"));
            bw.Write((uint)1); // slot 1
            bw.Write((uint)22); // offset
            bw.Write((uint)compressed.Length);
            bw.Write(compressed);
        }
        var rpycRes = detector.Detect(Path.Combine(renpyRpyc, "RpycGame.exe"));
        Assert.Contains(rpycRes.Candidates, c => c.Path == Path.Combine(known.Paths["Roaming"], "RenPy", "CustomRpycSave-998877"));

        // Godot Engine (<ExeName>.pck)
        string godot = directory.File("StarlightVN"); Directory.CreateDirectory(godot);
        File.WriteAllBytes(Path.Combine(godot, "StarlightVN.exe"), [0]);
        File.WriteAllBytes(Path.Combine(godot, "StarlightVN.pck"), [0]);
        var godotRes = detector.Detect(Path.Combine(godot, "StarlightVN.exe"));
        Assert.Equal("Godot Engine", godotRes.Engine);
        Assert.Contains(godotRes.Candidates, c => c.Path == Path.Combine(known.Paths["Roaming"], "Godot", "app_userdata", "StarlightVN"));

        // Unreal Engine (<Root>/<Project>/Binaries/Win64/*-Shipping.exe + <Root>/Engine/Binaries)
        string ueRoot = directory.File("UnrealVN");
        Directory.CreateDirectory(Path.Combine(ueRoot, "Engine", "Binaries"));
        string ueBin = Path.Combine(ueRoot, "MoonProject", "Binaries", "Win64");
        Directory.CreateDirectory(ueBin);
        string ueExe = Path.Combine(ueBin, "MoonProject-Win64-Shipping.exe");
        File.WriteAllBytes(ueExe, [0]);
        var ueRes = detector.Detect(ueExe);
        Assert.Equal("Unreal Engine", ueRes.Engine);
        Assert.Contains(ueRes.Candidates, c => c.Path == Path.Combine(known.Paths["Local"], "MoonProject", "Saved", "SaveGames"));
    }

    [Fact]
    public void NScripterAndRpgMakerPatternSavesNeverIncludeGameData()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        var detector = new GameDetector(known);

        // NScripter with nscript.dat, gloval.sav, kidoku.dat, save1.dat
        string nsc = directory.File("nsc"); Directory.CreateDirectory(nsc);
        File.WriteAllBytes(Path.Combine(nsc, "arc.exe"), [0]);
        File.WriteAllBytes(Path.Combine(nsc, "nscript.dat"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(nsc, "nsa.dat"), [4, 5, 6]);
        File.WriteAllBytes(Path.Combine(nsc, "gloval.sav"), [7]);
        File.WriteAllBytes(Path.Combine(nsc, "kidoku.dat"), [8]);
        File.WriteAllBytes(Path.Combine(nsc, "save1.dat"), [9]);
        var nscRes = detector.Detect(Path.Combine(nsc, "arc.exe"));
        Assert.Equal("NScripter / ONScripter", nscRes.Engine);
        var patCandidate = Assert.Single(nscRes.Candidates, c => c.Pattern is not null);
        Assert.Equal(3, patCandidate.FileCount); // gloval.sav, kidoku.dat, save1.dat — NOT nscript.dat or nsa.dat!
        Assert.Equal(new[] { "gloval.sav", "kidoku.dat", "save1.dat" }, SaveFiles.Matching(nsc, patCandidate.Pattern!).Select(p => Path.GetFileName(p)).Order().ToArray());

        // RPG Maker VX Ace with Game.rgss3a, Data/System.rvdata2, and Save01.rvdata2
        string vxAce = directory.File("vxace"); Directory.CreateDirectory(Path.Combine(vxAce, "Data"));
        File.WriteAllBytes(Path.Combine(vxAce, "Game.exe"), [0]);
        File.WriteAllBytes(Path.Combine(vxAce, "Game.rgss3a"), [0]);
        File.WriteAllText(Path.Combine(vxAce, "Game.ini"), "[Game]\r\nTitle=霧の館\r\n");
        File.WriteAllBytes(Path.Combine(vxAce, "Data", "System.rvdata2"), [1]);
        File.WriteAllBytes(Path.Combine(vxAce, "Save01.rvdata2"), [2]);
        var vxRes = detector.Detect(Path.Combine(vxAce, "Game.exe"));
        Assert.Equal("RPG ツクール VX Ace", vxRes.Engine);
        Assert.Equal("霧の館", vxRes.Identity.DisplayName);
        var vxPat = Assert.Single(vxRes.Candidates, c => c.Pattern == "Save*.rvdata2");
        Assert.Equal(1, vxPat.FileCount);
    }

    [Fact]
    public void MyGamesHubAndFullWidthTitleNormalizationMatchKnownFolders()
    {
        using var directory = new TempDirectory(); var known = Fixtures.Known(directory);
        string install = directory.File("ゆずソフト/Senren"); Directory.CreateDirectory(install);
        string exe = Path.Combine(install, "Senren.exe"); File.WriteAllBytes(exe, [0]);
        string myGamesSave = Path.Combine(known.Paths["Documents"], "My Games", "ゆずソフト", "千恋＊万花");
        Directory.CreateDirectory(myGamesSave);
        File.WriteAllBytes(Path.Combine(myGamesSave, "system.sav"), [1]);
        var res = new GameDetector(known).Detect(new GameIdentity(exe, "千恋*万花", "千恋*万花", ""));
        Assert.Contains(res.Candidates, c => c.Path == myGamesSave && c.HasFiles);
    }
}
