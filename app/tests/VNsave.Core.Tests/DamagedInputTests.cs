using System.Text;

namespace VNsave.Core.Tests;

public sealed class DamagedInputTests
{
    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"games\":null}")]
    [InlineData("{\"games\":[null]}")]
    [InlineData("{\"games\":[{\"definition\":null,\"executable_path\":\"a\",\"locations\":[]}]}")]
    public async Task DamagedRegistrationsAreReportedAndLeftAsTheyAre(string content)
    {
        using var directory = new TempDirectory(); var repository = new LocalRepository(directory.Path);
        File.WriteAllText(repository.GamesPath, content);
        await Assert.ThrowsAsync<UserError>(() => repository.LoadAsync());
        Assert.Equal(content, File.ReadAllText(repository.GamesPath));
    }

    [Fact]
    public void ASecondInstanceIsRefusedUnderTheCurrentName()
    {
        using var directory = new TempDirectory(); var repository = new LocalRepository(directory.Path);
        using var held = repository.AcquireLock();
        Assert.Contains("Tsuzuri", Assert.Throws<UserError>(() => repository.AcquireLock()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALockedConfigFileDoesNotStopDetection()
    {
        using var directory = new TempDirectory(); string install = directory.File("Novel"); Directory.CreateDirectory(install);
        File.WriteAllBytes(Path.Combine(install, "Novel.exe"), [0]); File.WriteAllBytes(Path.Combine(install, "data.xp3"), [0]);
        File.WriteAllText(Path.Combine(install, "Config.tjs"), "System.title = \"Title\";");
        using var locked = new FileStream(Path.Combine(install, "Config.tjs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = new GameDetector(Fixtures.Known(directory)).Detect(Path.Combine(install, "Novel.exe"));
        Assert.Equal("吉里吉里", result.Engine);
        Assert.Contains(result.Candidates, c => c.Path == Path.Combine(install, "savedata"));
    }

    [Theory]
    [InlineData("resources/app/data/system/Config.tjs")]
    [InlineData("data/system/Config.tjs")]
    public void ALockedTyranoConfigIsNotReportedAsUnsupported(string relative)
    {
        using var directory = new TempDirectory(); string install = directory.File("Novel"), config = Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllBytes(Path.Combine(install, "Novel.exe"), [0]); File.WriteAllBytes(Path.Combine(install, "nw.dll"), [0]);
        File.WriteAllBytes(Path.Combine(install, "novel_sf.sav"), [1]);
        File.WriteAllText(config, ";configSave=file\n;projectID=novel\n;System.title=Title\n");
        var detector = new GameDetector(Fixtures.Known(directory)); string exe = Path.Combine(install, "Novel.exe");
        using (new FileStream(config, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var locked = detector.Detect(exe);
            Assert.DoesNotContain("未対応", locked.Engine, StringComparison.Ordinal);
            Assert.Contains(locked.Candidates, c => c is { Pattern: "*.sav", FileCount: 1 });
        }
        var result = detector.Detect(exe);
        Assert.Equal("TyranoScript", result.Engine); Assert.Equal("Title", result.Identity.DisplayName);
        Assert.Contains(result.Candidates, c => c is { Pattern: "novel_*.sav", FileCount: 1 });
        // A readable config that says nothing about files does mean the browser.
        File.WriteAllText(config, ";configSave=webstorage\n");
        Assert.Contains("未対応", detector.Detect(exe).Engine, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("Novel.")]
    public void AnUnusableRenpySaveNameDoesNotStopDetection(string name)
    {
        using var directory = new TempDirectory(); string install = directory.File("Novel"); Directory.CreateDirectory(Path.Combine(install, "renpy"));
        Directory.CreateDirectory(Path.Combine(install, "game"));
        File.WriteAllBytes(Path.Combine(install, "Novel.exe"), [0]);
        File.WriteAllText(Path.Combine(install, "game", "options.rpy"), "define config.save_directory = '" + name + "'");
        var result = new GameDetector(Fixtures.Known(directory)).Detect(Path.Combine(install, "Novel.exe"));
        Assert.Equal("Ren'Py", result.Engine);
        Assert.Contains(result.Candidates, c => c.Path == Path.Combine(install, "game", "saves"));
    }

    [Theory]
    [InlineData("\"0\"", true)]
    [InlineData("0", true)]
    [InlineData("null", false)]
    [InlineData("true", false)]
    [InlineData("{}", false)]
    [InlineData("\"-1\"", false)]
    [InlineData("\"x\"", false)]
    [InlineData("9223372036854775807", false)] // Added to the base it would wrap around to a negative position.
    [InlineData("\"9223372036854775807\"", false)]
    public void AsarOffsetsAreCheckedBeforeReading(string offset, bool readable)
    {
        using var directory = new TempDirectory(); string path = directory.File("app.asar");
        byte[] header = Encoding.UTF8.GetBytes("{\"files\":{\"a.txt\":{\"size\":5,\"offset\":" + offset + "}}}");
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(4u); writer.Write((uint)header.Length + 8); writer.Write((uint)header.Length + 4); writer.Write((uint)header.Length);
            writer.Write(header); writer.Write("hello"u8);
        }
        Assert.Equal(readable ? "hello" : null, EngineConfigs.TryReadAsarText(path, "a.txt"));
        Assert.Null(EngineConfigs.TryReadAsarText(path, "a.txt/b.txt"));
    }

    [Fact]
    public void ARpycSlotPastTheEndIsIgnored()
    {
        using var directory = new TempDirectory(); Directory.CreateDirectory(directory.File("game"));
        using (var writer = new BinaryWriter(File.Create(Path.Combine(directory.Path, "game", "options.rpyc"))))
        {
            writer.Write("RENPY RPC2"u8); writer.Write(1u); writer.Write(uint.MaxValue - 10); writer.Write(100u); // The sum wraps around in 32 bits.
            writer.Write(new byte[200]);
        }
        Assert.Null(EngineConfigs.FindRenpy(directory.Path).SaveDirectory);
    }

    [Fact]
    public void SecretsCanBeRegisteredWhileErrorsAreFormatted()
    {
        var redactor = new SecretRedactor(); redactor.Register("first-secret");
        Parallel.For(0, 2000, i =>
        {
            if (i % 2 == 0) redactor.Register("secret-" + i);
            else Assert.DoesNotContain("first-secret", redactor.Redact("value first-secret"), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("code=value", "受け付けました")]
    [InlineData("error=access_denied", "許可されませんでした")]
    public async Task TheBrowserPageSaysWhetherAccessWasGranted(string answer, string expected)
    {
        using var receiver = OAuthLoopback.Start("127.0.0.1", [0]);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task<string> receive = receiver.WaitForCodeAsync("expected", cancellation.Token);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        string page = await http.GetStringAsync(receiver.RedirectUri + "?state=expected&" + answer, cancellation.Token);
        Assert.Contains(expected, page, StringComparison.Ordinal);
        Assert.Contains("Tsuzuri", page, StringComparison.Ordinal);
        if (answer.StartsWith("error", StringComparison.Ordinal)) await Assert.ThrowsAsync<UserError>(() => receive); else await receive;
    }
}
