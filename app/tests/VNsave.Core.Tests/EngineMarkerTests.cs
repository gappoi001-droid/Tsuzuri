using System.IO.Compression;
using System.Text;

namespace VNsave.Core.Tests;

public sealed class EngineMarkerTests : IDisposable
{
    private readonly TempDirectory directory = new();
    private readonly KnownFolders known;
    private readonly GameDetector detector;
    private readonly string install;

    public EngineMarkerTests()
    {
        known = Fixtures.Known(directory);
        detector = new(known);
        install = directory.File("硝子町の郵便屋");
        Put("glasstown.exe", [0]);
    }
    public void Dispose() => directory.Dispose();

    private string Put(string relative, byte[] bytes)
    {
        string path = Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
    private string Put(string relative, string text) => Put(relative, Encoding.UTF8.GetBytes(text));
    private DetectionResult Detect(string exe = "glasstown.exe") => detector.Detect(Path.Combine(install, exe));
    private string Known(string root, params string[] below) => Path.Combine([known.Paths[root], .. below]);
    private static SaveCandidate? At(DetectionResult result, string path) => result.Candidates.FirstOrDefault(c => c.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    [Theory]
    [InlineData("dll/PAL.dll|data.pac", "Softpal", "save")]
    [InlineData("data.dts|runtime.rts", "SRPG Studio", "save")]
    [InlineData("sysprg.arc", "BGI / Ethornell", "save")]
    [InlineData("GameSA.ald", "System3.x (AliceSoft)", null)]
    [InlineData("SYS5INI.BIN", "AGE (Eushully)", null)]
    [InlineData("scr.paz", "MUSICA (minori)", null)]
    [InlineData("Script.pac|System.pac", "NeXAS", null)]
    [InlineData("game.rio|game.ici", "rUGP (age)", null)]
    [InlineData("game.rio", "不明", null)]
    [InlineData("AdvData/a.dat", "CIRCUS", null)]
    [InlineData("acsetup.cfg", "Adventure Game Studio", null)]
    [InlineData("nscr_sec.dat", "NScripter / ONScripter", null)]
    public void FilesBesideTheExecutableNameTheEngine(string files, string engine, string? save)
    {
        foreach (string file in files.Split('|')) Put(file, [0]);
        var result = Detect();
        Assert.Equal(engine, result.Engine);
        if (save is not null) Assert.NotNull(At(result, Path.Combine(install, save)));
    }

    [Theory]
    [InlineData("scenario.arc", "MajiroArcV3.000\0", "Majiro", "savedata")]
    [InlineData("data01000.arc", "PackFile    \u0001\0\0\0", "BGI / Ethornell", "save")]
    [InlineData("data01000.arc", "BURIKO ARC20\u0001\0\0\0", "BGI / Ethornell", "save")]
    [InlineData("voice.pac", "PAC \0\0\0\0\u0011\0\0\0\0\0\0\0", "Softpal", "save")]
    [InlineData("voice.pac", "PAC\0\u0011\0\0\0\0\0\0\0\0\0\0\0", "NeXAS", null)]
    [InlineData("data/scene.int", "KIF\0\u0011\0\0\0\0\0\0\0\0\0\0\0", "CatSystem2", "save")]
    [InlineData("bin.arc", "ESC-ARC2\0\0\0\0\0\0\0\0", "Escude", "save")]
    [InlineData("game.pak", "KCAP\0\0\0\0\0\0\0\0\0\0\0\0", "Leaf / AQUAPLUS", null)]
    [InlineData("game.arc", "something else 1", "不明", null)]
    [InlineData("game.arc", "PA", "不明", null)]
    public void TheFirstBytesOfAnArchiveNameTheEngine(string file, string head, string engine, string? save)
    {
        Put(file, Encoding.Latin1.GetBytes(head));
        var result = Detect();
        Assert.Equal(engine, result.Engine);
        if (save is not null) Assert.NotNull(At(result, Path.Combine(install, save)));
    }

    [Theory]
    [InlineData(@"\x24\x28\x61\x70\x70\x64\x61\x74\x61\x70\x61\x74\x68\x29\x5c\x661f\x306e\x8a69", "Roaming", "星の詩")]
    [InlineData(@"$(personalpath)\Brand\Title", "Documents", "Brand/Title")]
    [InlineData(@"$(savedgamespath)\Title", "SavedGames", "Title")]
    [InlineData(@"$(vistapath)\Title", "Roaming", "Title")]
    [InlineData(@"$(exepath)\sd", "Install", "sd")]
    [InlineData(@"$(exepath)", null, null)]
    [InlineData(@"$(exepath)\..\other", null, null)]
    [InlineData(@"C:\Saves", null, null)]
    public void TheDataPathOfKiriKiriIsRead(string value, string? root, string? relative) =>
        Assert.Equal(root is null ? null : new KnownPath(root, relative!), EngineConfigs.ParseKiriKiriDataPath(value));

    [Fact]
    public void AKiriKiriGameSavesWhereItsOptionFileSays()
    {
        Put("data.xp3", [0]);
        Put("glasstown.cf", "; ====\r\n; NAME=\"VALUE\"\r\ncontfreq=\"\\x36\\x30\"\r\ndatapath=\"" + string.Concat(@"$(appdatapath)\硝子町".Select(c => "\\x" + ((int)c).ToString("x"))) + "\"\r\n");
        Assert.NotNull(At(Detect(), Known("Roaming", "硝子町")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(-1)]
    public void AnOpenArchiveTellsTheTitleAndTheSaveFolder(int mode)
    {
        string config = ";System.title = \"星の詩\";\r\n;saveDataLocation = System.personalPath + \"Brand\\\\星の詩\";\r\n";
        Put("data.xp3", Xp3("system/Config.tjs", mode < 0 ? Encoding.GetEncoding(932).GetBytes(config) : Scramble(config, mode), isProtected: false));
        var result = Detect();
        Assert.Equal("星の詩", result.Identity.DisplayName);
        Assert.NotNull(At(result, Known("Documents", "Brand", "星の詩")));
    }

    [Fact]
    public void AProtectedOrBrokenArchiveIsLeftAlone()
    {
        byte[] archive = Xp3("system/Config.tjs", Encoding.UTF8.GetBytes(";System.title = \"星の詩\";"), isProtected: true);
        Put("data.xp3", archive);
        Assert.Equal("glasstown", Detect().Identity.DisplayName);
        byte[] open = Xp3("system/Config.tjs", Encoding.UTF8.GetBytes(";System.title = \"星の詩\";"), isProtected: false);
        var random = new Random(5);
        for (int i = 0; i < 300; i++)
        {
            byte[] broken = [.. open[..random.Next(1, open.Length + 1)]];
            for (int n = 0; n < 3; n++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            Put("data.xp3", broken);
            Assert.Equal("吉里吉里", Detect().Engine);
        }
    }

    [Fact]
    public void ABareFolderNameOfKagIsBelowTheGame()
    {
        Put("data.xp3", [0]); Put("data/system/Config.tjs", ";saveDataLocation = \"mysaves\";");
        Assert.NotNull(At(Detect(), Path.Combine(install, "mysaves")));
    }

    [Theory]
    [InlineData(";saveDataLocation = ;")]
    [InlineData(";saveDataLocation =  ;")]
    [InlineData(";saveDataLocation = \"\";")]
    [InlineData("saveDataLocation=")]
    public void AnEmptySaveFolderInTheSettingsIsIgnored(string line)
    {
        Put("data.xp3", [0]); Put("data/system/Config.tjs", line);
        Assert.Equal(Path.Combine(install, "savedata"), Assert.Single(Detect().Candidates).Path);
    }

    [Fact]
    public void BrowserSavesAreOfferedOnlyWhenTheFolderIsNotATemplates()
    {
        Put("resources/app/data/system/Config.tjs", ";configSave=webstorage\n;projectID=novel\n");
        // The name that every game made from the template shares: syncing it would carry the other games' saves along.
        Put("resources/app/package.json", """{"name":"tyranogame"}""");
        Directory.CreateDirectory(Known("Roaming", "tyranogame", "Local Storage"));
        var shared = Detect();
        Assert.Equal("TyranoScript（ブラウザ保存・未対応）", shared.Engine);
        Assert.DoesNotContain(shared.Candidates, c => c.Path.Contains("tyranogame", StringComparison.Ordinal));

        Put("resources/app/package.json", """{"name":"another-name","productName":"OtherName"}""");
        Directory.CreateDirectory(Known("Roaming", "OtherName", "Local Storage", "leveldb"));
        File.WriteAllText(Known("Roaming", "OtherName", "Local Storage", "leveldb", "000003.log"), "x");
        var other = Detect();
        Assert.Equal("TyranoScript（ブラウザ保存）", other.Engine);
        Assert.False(other.IsPreselected(At(other, Known("Roaming", "OtherName", "Local Storage"))!));

        Put("resources/app/package.json", """{"name":"glasstown"}""");
        Directory.CreateDirectory(Known("Roaming", "glasstown", "Local Storage", "leveldb"));
        File.WriteAllText(Known("Roaming", "glasstown", "Local Storage", "leveldb", "000003.log"), "x");
        var own = Detect();
        Assert.True(own.IsPreselected(At(own, Known("Roaming", "glasstown", "Local Storage"))!));
    }

    [Fact]
    public void AnNwJsPackageIsReadFromItsZip()
    {
        using (var memory = new MemoryStream())
        {
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            using (var writer = new StreamWriter(zip.CreateEntry("package.json").Open())) writer.Write("""{"name":"glasstown","main":"index.html"}""");
            Put("package.nw", memory.ToArray());
        }
        var result = Detect();
        Assert.Equal("Electron / NW.js", result.Engine);
        Assert.NotNull(At(result, Known("Local", "glasstown", "User Data", "Default", "Local Storage")));
    }

    [Fact]
    public void EnginesThatNameTheFolderAfterTheProjectAreFollowed()
    {
        // data.win: FORM, GEN8, and at 56 the place of the project's name.
        byte[] data = new byte[200];
        "FORM"u8.CopyTo(data); "GEN8"u8.CopyTo(data.AsSpan(8)); BitConverter.GetBytes(120u).CopyTo(data, 56); BitConverter.GetBytes(10u).CopyTo(data, 116); "GlassNovel"u8.CopyTo(data.AsSpan(120));
        string win = Put("data.win", data);
        Assert.Equal(("GameMaker", true), (Detect().Engine, At(Detect(), Known("Local", "GlassNovel")) is not null));
        BitConverter.GetBytes(uint.MaxValue).CopyTo(data, 56); File.WriteAllBytes(win, data);
        Assert.NotEqual("GameMaker", Detect().Engine);
        File.Delete(win);

        string air = Put("META-INF/AIR/application.xml", """<application xmlns="http://ns.adobe.com/air/application/32.0"><id>jp.example.glass</id></application>""");
        Assert.Equal(("Adobe AIR", true), (Detect().Engine, At(Detect(), Known("Roaming", "jp.example.glass", "Local Store")) is not null));
        File.Delete(air);

        string cocos = Put("libcocos2d.dll", [0]);
        Assert.Equal(("Cocos2d-x", true), (Detect().Engine, At(Detect(), Known("Local", "glasstown")) is not null));
        File.Delete(cocos);

        Put("glasstown.exe", [.. new byte[2000], .. "GDPC"u8]);
        Assert.Equal(("Godot Engine", true), (Detect().Engine, At(Detect(), Known("Roaming", "Godot", "app_userdata", "glasstown")) is not null));
        Put("glasstown.exe", [0]);

        Put("glasstown_Data/app.info", "Brand\nGlass");
        Assert.Equal(("Unity", true), (Detect().Engine, At(Detect(), Known("LocalLow", "Brand", "Glass")) is not null));
        Assert.Equal("Glass", Detect().Identity.DisplayName);
    }

    [Theory]
    [InlineData("Documents", "Brand/glasstown")]
    [InlineData("Roaming", "硝子町の郵便屋 セーブデータ")]
    [InlineData("ProgramData", "Brand/GlassTown_savedata")]
    [InlineData("PublicDocuments", "硝子町の郵便屋")]
    public void FoldersNamedAfterTheExecutableOrWithASaveSuffixAreFound(string root, string folder)
    {
        known.Paths[root] = directory.File(root);
        string path = Path.Combine(known.Paths[root], folder.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(path); File.WriteAllText(Path.Combine(path, "1.dat"), "x");
        var result = Detect();
        Assert.True(result.IsPreselected(At(result, path)!));
        var described = known.Describe("save1", path, install);
        Assert.Equal((root, folder), (described.Base, described.RelativePath));
        Assert.Equal(path, known.Resolve(described, install));
    }

    [Theory]
    [InlineData("硝子町の郵便屋 体験版")]
    [InlineData("硝子町の郵便屋2")]
    public void AnotherTitlesFolderIsNotTaken(string folder)
    {
        Directory.CreateDirectory(Known("Documents", folder));
        Assert.Null(At(Detect(), Known("Documents", folder)));
    }

    [Fact]
    public void SavesBesideTheExecutableAreTakenByName()
    {
        Put("GameSA.ald", [0]); Put("slot1.asd", [1]); Put("save01.dat", [1]); Put("data.dat", [1]);
        var loose = Assert.Single(Detect().Candidates, c => c.Pattern is not null);
        Assert.Equal(("*.asd;save*.dat", 2), (loose.Pattern, loose.FileCount));
        SaveFiles.ValidatePattern(loose.Pattern!);
        // Saves in a folder of their own come first.
        Put("savedata/1.dat", [1]);
        Assert.DoesNotContain(Detect().Candidates, c => c.Pattern is not null);
    }

    // ---- KiriKiri's formats, written the way its tools do ----

    private static byte[] Scramble(string text, int mode)
    {
        byte[] plain = Encoding.Unicode.GetBytes(text);
        using var result = new MemoryStream(); result.Write([0xFE, 0xFE, (byte)mode, 0xFF, 0xFE]);
        if (mode == 2) { byte[] packed = Pack(plain); result.Write(BitConverter.GetBytes((long)packed.Length)); result.Write(BitConverter.GetBytes((long)plain.Length)); result.Write(packed); }
        else foreach (char c in text) result.Write(BitConverter.GetBytes((ushort)(mode == 1 ? (c & 0xAAAA) >> 1 | (c & 0x5555) << 1 : c >= 0x20 ? c ^ ((c & 0xFE) << 8 ^ 1) : c)));
        return result.ToArray();
    }
    private static byte[] Pack(byte[] bytes)
    {
        using var memory = new MemoryStream();
        using (var zlib = new ZLibStream(memory, CompressionLevel.Fastest, leaveOpen: true)) zlib.Write(bytes);
        return memory.ToArray();
    }
    private static byte[] Chunk(string tag, byte[] data) => [.. Encoding.ASCII.GetBytes(tag), .. BitConverter.GetBytes((long)data.Length), .. data];
    private static byte[] Xp3(string name, byte[] content, bool isProtected)
    {
        byte[] stored = Pack(content);
        const long start = 40;
        byte[] Entry(string file, long at, byte[] data, int full) => Chunk("File",
        [
            .. Chunk("info", [.. BitConverter.GetBytes(isProtected ? 0x80000000u : 0u), .. BitConverter.GetBytes((long)full), .. BitConverter.GetBytes((long)data.Length), .. BitConverter.GetBytes((ushort)file.Length), .. Encoding.Unicode.GetBytes(file), 0, 0]),
            .. Chunk("segm", [.. BitConverter.GetBytes(1u), .. BitConverter.GetBytes(at), .. BitConverter.GetBytes((long)full), .. BitConverter.GetBytes((long)data.Length)]),
            .. Chunk("adlr", [0, 0, 0, 0])
        ]);
        byte[] index = [.. Entry("startup.tjs", start, stored, content.Length), .. Entry(name, start, stored, content.Length)], packed = Pack(index);
        return
        [
            0x58, 0x50, 0x33, 0x0D, 0x0A, 0x20, 0x0A, 0x1A, 0x8B, 0x67, 0x01, .. BitConverter.GetBytes(0x17L), .. BitConverter.GetBytes(1), 0x80, .. BitConverter.GetBytes(0L), .. BitConverter.GetBytes(start + stored.Length),
            .. stored, 1, .. BitConverter.GetBytes((long)packed.Length), .. BitConverter.GetBytes((long)index.Length), .. packed
        ];
    }
}
