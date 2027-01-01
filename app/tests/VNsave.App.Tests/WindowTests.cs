using VNsave.Core.Tests;

namespace VNsave.App.Tests;

// The whole way through the window, against a local double of Dropbox. Each class runs beside the others.
public sealed class TwoPcTests
{
    [Fact]
    public Task ASaveGoesToTheOtherPcAndBack() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var first = new Pc(cloud, "pc1"); using var second = new Pc(cloud, "pc2");
        await first.OpenAsync();
        Assert.Equal("まだゲームがありません", first.Window.WelcomeTitle.Text);
        first.Save("灯台守", "前からのセーブ");
        await first.Add("灯台守");
        Assert.Equal(("灯台守", "灯台守 を登録しました。"), (first.Entry.Title, first.Status));
        await Ui.Until(() => first.Entry.State == GameState.Changed, "送っていないセーブに気づく");
        Assert.Equal("続きから", first.Main);

        await first.PlayAsync("灯台守", "1 日目");
        Assert.Equal("灯台守 のセーブを送りました。", first.Status);
        Assert.Equal([RowMark.Here, RowMark.None], first.Entry.Record.Select(r => r.Mark));
        Assert.Equal(["1分未満遊んで保存", "最初に送ったセーブ"], first.Entry.Record.Select(r => r.Text));
        Assert.Equal("最新のセーブは、この PC から送ったものです。", first.Window.SentenceText.Text);

        await second.OpenAsync();
        Assert.Equal((GameState.Unset, "この PC で設定する"), (second.Entry.State, second.Main));
        second.Window.PickGame = _ => second.Exe("灯台守");
        Ui.Press(second.Window.MainButton);
        await second.Answer("実行ファイルを選ぶ");
        await second.Ready();
        Assert.Equal("1 日目", second.Read("灯台守"));
        Assert.Equal("もう 1 台の最新のセーブを、この PC に取り込み済みです。", second.Entry.Sentence);
        await second.PlayAsync("灯台守", "2 日目");

        await first.Window.RefreshAsync();
        Assert.Equal(GameState.Incoming, first.Entry.State);
        Assert.Equal([(Place.OtherPc, RowMark.Incoming), (Place.ThisPc, RowMark.Here), (Place.ThisPc, RowMark.None)], first.Entry.Record.Select(r => (r.Place, r.Mark)));
        string? read = null;
        first.Play.During = () => { read = first.Read("灯台守"); return Task.CompletedTask; };
        Ui.Press(first.Window.MainButton);
        await first.Ready();
        Assert.Equal("2 日目", read);
        // Nothing was saved this time, so there is a session but no new generation.
        Assert.Equal("灯台守 を終えました。セーブは変わっていません。", first.Status);
        Assert.Equal([(Place.Unknown, RowMark.None), (Place.OtherPc, RowMark.Here)], first.Entry.Record.Take(2).Select(r => (r.Place, r.Mark)));
    });
}

public sealed class RestartTests
{
    [Fact]
    public Task TheLastSessionIsStillThereAfterARestartWithoutAConnection() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync();
        await pc.Add("灯台守");
        await pc.PlayAsync("灯台守", "1");
        var played = pc.Entry.Play; string[] record = pc.Entry.Record.Select(r => r.Text).ToArray();
        Assert.NotNull(played); Assert.Equal(["1分未満遊んで保存"], record);

        pc.Quit(); pc.Offline = true;
        await pc.OpenAsync();
        Assert.Equal(played, pc.Entry.Play);
        Assert.Equal(record, pc.Entry.Record.Select(r => r.Text));
    });
}

public sealed class OfflineTests
{
    [Fact]
    public Task AGameCanBePlayedOfflineAndIsSentLater() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync();
        await pc.Add("歌姫");
        Assert.Equal("はじめから", pc.Main);
        await pc.PlayAsync("歌姫", "1");
        int saves = Generations(cloud);

        pc.Offline = true;
        pc.Play.During = () => { pc.Save("歌姫", "2"); return Task.CompletedTask; };
        Ui.Press(pc.Window.MainButton);
        await pc.Answer("このまま始める");
        await pc.Ready();
        Assert.Equal((2, GameState.Unsent), (pc.Play.Starts, pc.Entry.State));
        Assert.StartsWith("オフラインのため", pc.Status);
        Assert.Equal(RowMark.Unsent, pc.Entry.Record[0].Mark);
        Assert.Equal("Dropbox につながりません", pc.Window.AccountText.Text);

        // Started again without a connection, the record is still there.
        pc.Quit();
        pc.Start(); await pc.Ready();
        Assert.Equal((GameState.Unsent, 2), (pc.Entry.State, pc.Entry.Record.Count));
        Assert.NotNull(pc.Entry.Play);
        Assert.Equal(saves, Generations(cloud));

        pc.Offline = false;
        await pc.Window.RefreshAsync();
        Assert.Equal((GameState.Ready, saves + 1), (pc.Entry.State, Generations(cloud)));
        Assert.Equal([RowMark.Here, RowMark.None], pc.Entry.Record.Select(r => r.Mark));
    });
    private static int Generations(Cloud cloud) => cloud.Dropbox.Files.Keys.Count(k => k.EndsWith("/complete.json", StringComparison.Ordinal));
}

public sealed class OfflineQuestionTests
{
    [Fact]
    public Task TryingAgainAsksAgainAndStoppingStartsNothing() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync(); await pc.Add("歌姫");
        pc.Offline = true;
        Ui.Press(pc.Window.MainButton);
        await pc.Answer("もう一度つなぐ");
        await pc.Answer("やめる");
        await pc.Ready();
        Assert.Equal((0, "やめました。"), (pc.Play.Starts, pc.Status));
        // Back online, the same button starts the game without a question.
        pc.Offline = false;
        await pc.PlayAsync("歌姫", "1");
        Assert.Equal((1, GameState.Ready), (pc.Play.Starts, pc.Entry.State));
    });
}

public sealed class SaveMenuTests
{
    [Fact]
    public Task SavesAreSentAndFetchedByHand() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        pc.Save("星見", "1");
        await pc.OpenAsync(); await pc.Add("星見");
        await pc.Choose(pc.Window.SaveButton, "この PC のセーブを送る");
        await pc.Ready();
        Assert.Equal("この PC のセーブを送りました。", pc.Status);
        // Never started from here, so there is no play time to show.
        Assert.EndsWith("に同期", ((RowView)pc.Window.Games.SelectedItem).Note);
        await pc.Choose(pc.Window.SaveButton, "この PC のセーブを送る");
        await pc.Ready();
        Assert.Equal("送るセーブはありません。Dropbox と同じです。", pc.Status);

        // Played without Tsuzuri: noticed the next time the window looks.
        pc.Save("星見", "壊したセーブ");
        pc.Window.Draw();
        await pc.Window.RefreshAsync();
        await Ui.Until(() => pc.Entry.State == GameState.Changed, "変わったセーブに気づく");
        Assert.Equal(RowMark.Changed, pc.Entry.Record[0].Mark);
        await pc.Choose(pc.Window.SaveButton, "クラウドの最新を取り込む…");
        Assert.Contains("この PC で保存したセーブに入れ替えます", pc.Question);
        await pc.Answer("取り込む");
        await pc.Ready();
        Assert.Equal("1", pc.Read("星見"));
        Assert.Contains(cloud.Dropbox.Files.Keys, k => k.Contains("/backups/", StringComparison.Ordinal));
        await Ui.Until(() => pc.Entry.State == GameState.Ready, "元に戻る");

        await pc.Choose(pc.Window.SaveButton, "Dropbox のバックアップを開く…");
        await pc.Answer("Dropbox を開く");
        await pc.Choose(pc.Window.OtherButton, "セーブのフォルダを開く");
        Assert.Equal(["https://www.dropbox.com/home/Apps", Path.GetDirectoryName(pc.SavePath("星見"))!], pc.Opened);
    });
}

public sealed class RegistrationTests
{
    [Fact]
    public Task AGameCanBeMovedRemovedAndSetUpAgain() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync(); await pc.Add("水葬");
        await pc.PlayAsync("水葬", "1");

        // The same game again is refused, with a reason.
        Ui.Press(pc.Window.AddButton);
        await pc.Answer("閉じる");
        Assert.Contains("もう登録されています", pc.Status);

        string old = Path.GetDirectoryName(pc.Exe("水葬"))!, moved = old + "2";
        Directory.Move(old, moved);
        pc.Window.Draw();
        Assert.Equal((GameState.Missing, "ゲームの場所を選び直す"), (pc.Entry.State, pc.Main));
        pc.Window.PickGame = _ => Path.Combine(moved, "game.exe");
        Ui.Press(pc.Window.MainButton);
        await pc.Answer("実行ファイルを選ぶ");
        // The folder gives the title here, so the new name is asked about.
        await pc.Answer("同じゲームとして使う");
        await pc.Ready();
        Assert.Equal("水葬 の場所を更新しました。", pc.Status);
        Assert.Equal(Path.Combine(moved, "game.exe"), pc.Entry.Local!.ExecutablePath);

        await pc.Choose(pc.Window.OtherButton, "この PC の登録を外す…");
        await pc.Answer("登録を残す");
        Assert.NotNull(pc.Entry.Local);
        await pc.Choose(pc.Window.OtherButton, "この PC の登録を外す…");
        await pc.Answer("登録を外す");
        await pc.Ready();
        Assert.Equal(GameState.Unset, pc.Entry.State);
        Assert.StartsWith("この PC では登録を外してあります", pc.Entry.Sentence);
        Assert.Empty(pc.Runtime.Repository.Library.Games);
        Assert.Equal("1", File.ReadAllText(Path.Combine(moved, "savedata", "slot.sav")));
    });
}

public sealed class LifetimeTests
{
    [Fact]
    public Task ClosingWhilePlayingAsksFirst() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync(); await pc.Add("残響");
        var end = new TaskCompletionSource();
        pc.Play.During = () => end.Task;
        Ui.Press(pc.Window.MainButton);
        await Ui.Until(() => pc.Main == "プレイ中", "プレイ中");
        bool closed = false; pc.Window.Closed += (_, _) => closed = true;
        pc.Window.Close();
        await pc.Answer("閉じずに待つ");
        Assert.False(closed);
        pc.Window.Close();
        await pc.Answer("止めて閉じる");
        await Ui.Until(() => closed, "閉じる");
    });

}

public sealed class SecondWindowTests
{
    [Fact]
    public Task ASecondTsuzuriSaysSoAndCloses() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc"); using var again = new Pc(cloud, "pc");
        await pc.OpenAsync();
        again.Start();
        bool closed = false; again.Window.Closed += (_, _) => closed = true;
        await Ui.Until(() => again.Options.Any(), "知らせ");
        Assert.Contains("既に起動しています", again.Question);
        await again.Answer("閉じる");
        await Ui.Until(() => closed, "閉じる");
        Assert.False(File.Exists(Path.Combine(pc.Root, "window.txt")));
    });

}

public sealed class StartTests
{
    [Fact]
    public Task TheListIsThereBeforeDropboxAnswers() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync(); await pc.Add("白夜"); await pc.PlayAsync("白夜", "1");
        pc.Quit();
        pc.Hold = new();
        pc.Start();
        await Ui.Until(() => pc.Window.Entries.Count == 1 && pc.Entry.Local is not null, "一覧", 3);
        Assert.Equal(("最新のセーブがあるか、Dropbox を確認しています。", 1), (pc.Entry.Sentence, pc.Entry.Record.Count));
        Assert.False(pc.Window.MainButton.IsEnabled);
        pc.Hold.SetResult();
        await pc.Ready();
        Assert.Equal("最新のセーブは、この PC から送ったものです。", pc.Entry.Sentence);
        Assert.True(pc.Window.MainButton.IsEnabled);
    });

}

public sealed class FailureTests
{
    [Fact]
    public Task AFailureIsShownAndTheNextSuccessClearsIt() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync(); await pc.Add("凪");
        pc.Play.Running = true;
        await pc.Window.UploadAsyncForTest("閉じる", pc);
        pc.Play.Running = false;
        pc.Window.Draw();
        Assert.Equal(GameState.Failed, pc.Entry.State);
        Assert.Contains("起動中は同期できません", pc.Window.SentenceText.Text);
        await pc.PlayAsync("凪", "1");
        Assert.Equal(GameState.Ready, pc.Entry.State);
    });
}

public sealed class KeyboardTests
{
    [Fact]
    public Task KeysStartSearchAndCancel() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync(); await pc.Add("水葬");
        Ui.Type(pc.Window.Games, System.Windows.Input.Key.Enter);
        await Ui.Until(() => pc.Play.Starts == 1, "Enter で始まる");
        await pc.Ready();
        pc.Window.Search.Text = "ない題名";
        Ui.Type(pc.Window.Search, System.Windows.Input.Key.Enter);
        Assert.False(pc.Window.Busy);
        pc.Window.Search.Text = "水";
        Ui.Type(pc.Window.Search, System.Windows.Input.Key.Enter);
        await Ui.Until(() => pc.Play.Starts == 2, "検索から始まる");
        await pc.Ready();
        Ui.Type(pc.Window.Search, System.Windows.Input.Key.Escape);
        Assert.Equal("", pc.Window.Search.Text);

        // The small button that a row shows under the pointer.
        Ui.Press(Ui.Find<System.Windows.Controls.Button>(pc.Window.Games).First());
        await Ui.Until(() => pc.Play.Starts == 3, "行のボタンで始まる");
        await pc.Ready();

        // Esc never picks the answer that changes something.
        foreach (var (button, item) in new[] { (pc.Window.OtherButton, "この PC の登録を外す…"), (pc.Window.AccountButton, "Dropbox の接続を解除…") })
        {
            await pc.Choose(button, item);
            await Ui.Until(() => pc.Options.Any(b => b.IsLoaded), item);
            Ui.Type(pc.Options.Last(), System.Windows.Input.Key.Escape);
            await Ui.Until(() => !pc.Window.Asked.Any, "質問が閉じる");
            await pc.Ready();
            Assert.NotNull(pc.Entry.Local);
            Assert.NotNull(pc.Credentials.Value);
        }
        Ui.Type(pc.Window.Games, System.Windows.Input.Key.F5);
        Assert.True(pc.Window.Busy);
        await pc.Ready();
        Assert.Equal("最新の状態を確認しました。", pc.Status);
    });
}

public sealed class SameEngineTests
{
    [Fact]
    public Task AnotherGameOfTheSameEngineIsAskedAbout() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        await pc.OpenAsync(); await pc.Add("水葬");
        pc.Save("歌姫", "歌姫のセーブ");
        pc.Window.PickGame = _ => pc.Exe("歌姫");
        Ui.Press(pc.Window.AddButton);
        await Ui.Until(() => pc.Options.Any(b => b.IsLoaded), "質問");
        Assert.Contains("登録済みのゲームと同じですか", pc.Question);
        Ui.Shoot(pc.Window.Root, "same-game");
        await pc.Answer("やめる"); await pc.Ready();
        Assert.Single(pc.Runtime.Repository.Library.Games);

        // The game's own folder, chosen by hand, takes a file name instead of everything in it.
        pc.Window.PickFolder = _ => Path.GetDirectoryName(pc.Exe("歌姫"));
        Ui.Press(pc.Window.AddButton);
        await pc.Answer("別のゲームとして登録する");
        await pc.Answer("別のフォルダを選ぶ…");
        await Ui.Until(() => pc.Window.Questions.Children.Count == 2, "ファイル名");
        await Task.Delay(60);
        Ui.Shoot(pc.Window.Root, "pattern");
        await pc.Answer("この名前で追加する");
        await Ui.Until(() => pc.Window.Questions.Children.Count == 1, "登録の画面に戻る");
        await Ui.Until(() => Ui.Find<System.Windows.Controls.CheckBox>(pc.Window.Questions).Count() == 2, "候補が増える");
        await pc.Answer("登録する"); await pc.Ready();
        Assert.Equal("歌姫 を登録しました。", pc.Status);
        Assert.Equal([null, "*.sav"], pc.Entry.Local!.Locations.Select(l => l.Pattern));
    });
}

public sealed class FirstStartTests
{
    [Fact]
    public Task TheWindowLeadsFromNothingToAGameInProgress() => Ui.RunAsync(async () =>
    {
        using var cloud = new Cloud(); using var pc = new Pc(cloud, "pc");
        pc.Credentials.Value = null;
        await pc.OpenAsync();
        Assert.Equal(("Dropbox につないで始めます", "Dropbox につなぐ"), (pc.Window.WelcomeTitle.Text, pc.Window.AccountText.Text));
        Ui.Shoot(pc.Window.Root, "welcome");
        pc.Quit();
        pc.Credentials.Value = "refresh";
        await pc.OpenAsync();
        Ui.Shoot(pc.Window.Root, "empty");
        pc.Save("白夜", "x");
        await pc.Add("白夜");
        var end = new TaskCompletionSource();
        pc.Play.During = () => end.Task;
        Ui.Press(pc.Window.MainButton);
        await Ui.Until(() => pc.Main == "プレイ中", "プレイ中");
        Assert.False(pc.Window.Games.IsEnabled);
        await Task.Delay(100);
        Ui.Shoot(pc.Window.Root, "playing");
        end.SetResult();
        await pc.Ready();

        // Signed out again, the game stays and can still be played.
        await pc.Choose(pc.Window.AccountButton, "Dropbox の接続を解除…");
        await pc.Answer("接続を解除する"); await pc.Ready();
        Assert.Equal(("Dropbox につなぐ", "Dropbox につないでいません。この PC のセーブで遊べます。"), (pc.Window.AccountText.Text, pc.Entry.Sentence));
        Assert.Null(pc.Credentials.Value);
        Ui.Shoot(pc.Window.Root, "signed-out");
    });
}

internal static class WindowActions
{
    public static async Task UploadAsyncForTest(this MainWindow window, string answer, Pc pc)
    {
        var upload = window.UploadAsync(window.Selected!);
        await pc.Answer(answer);
        await upload;
    }
}
