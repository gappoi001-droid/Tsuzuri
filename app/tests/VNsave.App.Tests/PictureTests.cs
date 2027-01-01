using System.Windows.Controls;
using VNsave.Core.Tests;

namespace VNsave.App.Tests;

// Pictures of the window with a library like a real one. They are written only when TSUZURI_SHOTS names a folder;
// TSUZURI_ICONS may name one with 1.png … 6.png to use as the games' icons. Without them the test still walks through every screen.
public sealed class PictureTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    // Days ago, minutes played, on the other PC.
    private static readonly (string Title, int Icon, (double Days, int Minutes, bool Other)[] Saves)[] Games =
    [
        ("硝子町の郵便屋", 6, [(3, 72, false), (4, 45, true), (5, 38, true), (12, 55, false), (31, 0, false)]),
        ("余白のカルテット", 3, [(6, 140, true), (7, 96, true), (13, 84, false), (14, 131, false), (20, 64, true), (34, 58, false), (77, 0, false)]),
        ("polaris", 2, [(7, 188, false), (9, 152, false), (10, 95, false), (14, 110, true), (21, 74, false), (77, 0, false)]),
        ("星間喫茶マーブル!!", 1, [(25, 77, true), (28, 92, false), (77, 0, false)]),
        ("八月の終電", 4, [(60, 72, false), (400, 0, false)]),
        ("とても長い題名のゲームがあっても、きちんと二行に収まるかどうかを確かめるための見本", 0, [(90, 30, false)]),
        ("灯台守の夏休み", 0, [(41, 118, true), (42, 160, true), (48, 0, true)])
    ];

    [Theory, InlineData("dark"), InlineData("light")]
    public Task EveryScreenIsDrawn(string name) => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        var library = new VNsave.Core.Library { AccountId = "dbid:example-test-account" };
        foreach (var (title, icon, saves) in Games)
        {
            string id = Guid.NewGuid().ToString("N"), remote = LocalRepository.RemoteGame(id);
            bool local = title != "灯台守の夏休み";
            string exe = pc.Exe(title, "game-" + id[..6] + ".exe");
            var definition = new CloudGame(id, title, Path.GetFileName(exe), "", icon == 2 ? "SiglusEngine" : "吉里吉里", [new("save1", "Install", "savedata")]);
            Put(cloud, remote + "/game.json", definition);
            pc.Save(title, "save of " + title);
            string hash = (await SaveArchive.ScanAsync([new("save1", Path.GetDirectoryName(pc.SavePath(title))!)])).ContentHash!;
            string? own = null, previous = null;
            foreach (var (days, minutes, other) in saves.Reverse())
            {
                var at = Now.AddDays(-days);
                string run = at.UtcDateTime.ToString("yyyyMMdd't'HHmmss'z'") + "-" + Guid.NewGuid().ToString("N")[..8];
                Put(cloud, remote + "/snapshots/" + run + "/complete.json", new SnapshotComplete(run, id, at, previous, other ? new string('b', 64) : hash, other ? "other" : library.DeviceId));
                if (minutes > 0) Put(cloud, remote + "/playtime/" + at.AddSeconds(-8).AddMinutes(-minutes).UtcDateTime.ToString("yyyyMMdd't'HHmmss'z'") + "-0a1b2c3d-" + minutes * 60 + ".json", new { });
                previous = run;
                if (!other) own = run;
            }
            if (icon > 0 && Environment.GetEnvironmentVariable("TSUZURI_ICONS") is { } icons) WriteIcon(Path.Combine(icons, icon + ".png"), Path.ChangeExtension(exe, ".ico"));
            if (title == "硝子町の郵便屋") own = previous;
            if (local) library.Games.Add(new() { Definition = definition, ExecutablePath = exe, WorkingDirectory = Path.GetDirectoryName(exe)!, Locations = [new("save1", Path.GetDirectoryName(pc.SavePath(title))!)], LastSnapshotId = own, LastContentHash = hash, LastSyncUtc = Now.AddDays(-3) });
            if (title == "八月の終電") File.Delete(exe);
        }
        await JsonFormat.SaveAtomicAsync(Path.Combine(pc.Root, "games.json"), library);

        File.WriteAllText(Path.Combine(pc.Root, "theme.txt"), name);
        Theme.Load(pc.Root);
        File.Delete(Path.Combine(pc.Root, "window.txt"));
        await pc.OpenAsync();
        await Ui.Until(() => pc.Window.Entries.Any(e => e.State == GameState.Incoming), "もう 1 台の新しいセーブ");
        Assert.Equal(7, pc.Window.Entries.Count);
        await Task.Delay(500);
        for (int i = 0; i < 7; i++)
        {
            pc.Window.Games.SelectedIndex = i;
            await Task.Delay(320);
            Ui.Shoot(pc.Window.Root, $"{name}-{i + 1}");
        }
        pc.Window.Games.SelectedIndex = 1;
        Ui.Press(pc.Window.OtherButton);
        await Task.Delay(150);
        if (Ui.Find<Border>(pc.Window.Menu!).FirstOrDefault() is { } menu) Ui.Shoot(menu, name + "-menu");
        pc.Window.Menu!.IsOpen = false;

        pc.Offline = true;
        Ui.Press(pc.Window.MainButton);
        await Ui.Until(() => pc.Options.Any(b => b.IsLoaded), "質問");
        await Task.Delay(100);
        Ui.Shoot(pc.Window.Root, name + "-offline");
        await pc.Answer("やめる"); await pc.Ready();
        pc.Offline = false; await pc.Window.RefreshAsync();

        string added = pc.Exe("夜明けのインターリュード");
        pc.Save("夜明けのインターリュード", "x");
        pc.Window.PickGame = _ => added;
        Ui.Press(pc.Window.AddButton);
        await Ui.Until(() => pc.Window.Questions.Children.Count > 0, "登録の画面");
        await Task.Delay(150);
        Ui.Shoot(pc.Window.Root, name + "-add");
        await pc.Answer("やめる"); await pc.Ready();
        await pc.Choose(pc.Window.OtherButton, "登録情報を見る");
        await Task.Delay(100);
        Ui.Shoot(pc.Window.Root, name + "-info");
        await pc.Answer("閉じる");

        pc.Window.Width = 980; pc.Window.Height = 620;
        pc.Window.Search.Text = "pola";
        await Task.Delay(300);
        Assert.Equal("polaris", pc.Entry.Title);
        Ui.Shoot(pc.Window.Root, name + "-narrow");
        pc.Quit();
    });

    private static int revision;
    private static void Put<T>(Cloud cloud, string path, T value) =>
        cloud.Dropbox.Files[path] = new(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value, JsonFormat.Options), Path.GetFileName(path), "id:" + ++revision, "rev" + revision);

    // An .ico file may hold a PNG as it is.
    private static void WriteIcon(string png, string path)
    {
        if (!File.Exists(png)) return;
        byte[] image = File.ReadAllBytes(png);
        int size = image[18] << 8 | image[19];
        using var file = new BinaryWriter(File.Create(path));
        file.Write([0, 0, 1, 0, 1, 0, (byte)size, (byte)size, 0, 0, 1, 0, 32, 0]);
        file.Write(image.Length); file.Write(22); file.Write(image);
    }
}
