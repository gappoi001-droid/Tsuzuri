using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace VNsave.App;

// What the window does.
public sealed partial class MainWindow
{
    // Replaced in the tests. Null means the user picked nothing.
    internal Func<string, string?> PickGame { get; set; } = title =>
    {
        var dialog = new OpenFileDialog { Filter = "ゲームの実行ファイル・ショートカット|*.exe;*.lnk", Title = title };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    };
    internal Func<string, string?> PickFolder { get; set; } = title =>
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FolderName : null;
    };

    private async Task StartAsync()
    {
        await RunAsync("一覧を読み込んでいます。", async () =>
        {
            var start = Task.Run(() => runtime.InitializeAsync(closing.Token));
            // The games are known well before Dropbox has answered.
            while (!start.IsCompleted && !runtime.Ready) await Task.WhenAny(start, Task.Delay(20));
            if (runtime.Ready && !start.IsCompleted) { if (runtime.SignedIn) SetWork(null, "処理中", "Dropbox を確認しています。"); else Draw(); }
            await start;
            return runtime.SignedIn ? "最新の状態を確認しました。" : "Dropbox につなぐと、セーブを同期できます。";
        }, offline: "オフラインです。この PC のセーブで遊べます。つながったら自動で同期します。");
        // Already running, or the registrations could not be read: nothing may run on an empty library.
        if (!closed && !runtime.Ready) { closeAnyway = true; Close(); return; }
        if (!closed && !overlays.Any) FocusList();
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (work is not null && !closeAnyway && !endingSession)
        {
            e.Cancel = true;
            // Closing during a question is an answer to it; the work then ends by itself.
            if (overlays.Any) { overlays.CancelAll(); return; }
            if (await overlays.AskAsync("いまの処理を止めて閉じますか？", "ゲームは終了しません。ただし、終わったあとのセーブは自動で送られなくなります。", 0,
                new Choice("閉じずに待つ"), new Choice("止めて閉じる", "送れなかったセーブは、次に始めるときに送ります。")) == 1) { closeAnyway = true; Close(); }
            return;
        }
        if (runtime.Ready) WindowFrame.Save(this, runtime.Repository.Root);
        closing.Cancel();
        overlays.CancelAll();
    }

    // ---- running one thing at a time ----

    private void SetWork(string? id, string label, string text, bool progress = true)
    {
        work = new(id, label, text);
        ShowProgress(progress);
        Say(Dot.Busy, text);
        Draw();
    }

    // The action returns what to say at the end, or null when the user stopped it. Errors of a game are kept until its next success.
    private async Task RunAsync(string text, Func<Task<string?>> action, GameEntry? entry = null, string label = "処理中", string? offline = null)
    {
        if (work is not null || closed) return;
        SetWork(entry?.Id, label, text);
        string? failure = null;
        try
        {
            // A save folder being read cannot be replaced.
            await StopScanAsync();
            string? done = await action();
            if (entry?.Local is not null && done is not null) runtime.Errors.Remove(entry.Id);
            Say(done is null || !runtime.SignedIn ? Dot.Off : Dot.Good, done ?? "やめました。");
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception error) when (offline is not null && IsOffline(error))
        {
            runtime.MarkConnectionFailed(); Say(Dot.Warn, offline); WriteLog(runtime.Redactor.FormatError(error));
        }
        catch (Exception error)
        {
            failure = runtime.Redactor.FormatError(error);
            if (IsOffline(error)) runtime.MarkConnectionFailed();
            if (entry?.Local is not null) runtime.Errors[entry.Id] = failure;
            Say(Dot.Bad, failure.Split('\n')[0]); WriteLog(failure);
        }
        finally { await library.KeepCloudAsync(); work = null; }
        if (closed) return;
        ShowProgress(false);
        Draw();
        if (failure is not null && await overlays.AskAsync("最後まで進められませんでした", failure, 0, new Choice("閉じる"), new Choice("ログを開く", Quiet: true)) == 1) OpenLog();
        Scan();
    }

    private void WriteLog(string text) { try { runtime.Log.Write(text); } catch (IOException) { } }

    // The network or Dropbox itself is unreachable, as opposed to a rejected sign-in that needs the user.
    private bool IsOffline(Exception error) => error is HttpRequestException || error is TaskCanceledException && !closing.IsCancellationRequested ||
        error is DropboxApiException { HttpStatus: 429 or >= 500 } || error is TokenEndpointException { HttpStatus: 429 or >= 500 };
    private static bool IsConnectionError(Exception error) => error is HttpRequestException or TokenEndpointException or TaskCanceledException or ConnectionUnavailableException ||
        error is DropboxApiException api && (api.HttpStatus is 401 or 403 or 429 || api.HttpStatus >= 500);

    // Compares the saves on this PC with what was last synced, one game after another, until other work begins.
    private void Scan()
    {
        if (closed || !Ready || scan is { Task.IsCompleted: false }) return;
        var stop = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        var games = entries.Where(e => e.Local is not null).OrderByDescending(e => e.Id == selectedId).Select(e => e.Local!).ToArray();
        scan = (Task.Run(async () =>
        {
            try
            {
                foreach (var game in games)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    if (await library.ScanAsync(game, stop.Token)) _ = Dispatcher.BeginInvoke(() => { if (Ready) Draw(); });
                }
            }
            catch (OperationCanceledException) { }
        }), stop);
    }

    private async Task StopScanAsync()
    {
        if (scan is not { } running) return;
        running.Stop.Cancel();
        await running.Task;
        running.Stop.Dispose();
        scan = null;
    }

    // ---- the connection ----

    internal Task RefreshAsync() => !Ready ? Task.CompletedTask : library.Link == Link.None ? ConnectAsync() : RunAsync("Dropbox の一覧を確認しています。", async () =>
    {
        await Task.Run(async () =>
        {
            await runtime.CheckConnectionAsync(closing.Token);
            await runtime.RetryPendingAllAsync(closing.Token);
            await runtime.Catalog.RefreshAsync(closing.Token);
        });
        return "最新の状態を確認しました。";
    }, offline: "Dropbox につながりませんでした。この PC のセーブで遊べます。");

    private Task ConnectAsync() => RunAsync("ブラウザで、Dropbox の接続を許可してください。", async () =>
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        var connect = Task.Run(() => runtime.ConnectAsync(stop.Token));
        var question = overlays.AskAsync("ブラウザで接続を許可してください", "Dropbox のページを開きました。許可すると、自動でここに戻ります。", 0, new Choice("やめる", Quiet: true));
        if (await Task.WhenAny(connect, question) == question) stop.Cancel(); else overlays.CancelAll();
        try { await connect; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !closing.IsCancellationRequested) { return null; }
        return "Dropbox につなぎました。";
    });

    private async Task DisconnectAsync()
    {
        if (await overlays.AskAsync("Dropbox の接続を解除しますか？", "セーブは、この PC にも Dropbox にも残ります。つなぎ直すまで、同期は止まります。", 0,
            new Choice("つないだままにする"), new Choice("接続を解除する")) != 1) return;
        await RunAsync("Dropbox の接続を解除しています。", async () =>
        {
            try { await runtime.DisconnectAsync(closing.Token); }
            finally { if (!runtime.SignedIn) library.ForgetCloud(); }
            return "Dropbox の接続を解除しました。";
        });
    }

    // ---- playing ----

    // What the large button does for the selected game.
    internal async Task PrimaryAsync()
    {
        if (!Ready || overlays.Any || Selected is not { } entry) return;
        switch (entry.State)
        {
            case GameState.Unset: await SetUpAsync(entry); break;
            case GameState.Missing: await RelinkAsync(entry); break;
            case GameState.Running: break;
            default:
                await RunAsync("最新のセーブを確認しています。", () => PlayAsync(entry.Local!), entry, "確認中",
                    "オフラインのため、セーブはこの PC に残しました。つながったら自動で送ります。");
                break;
        }
    }

    private async Task<string?> PlayAsync(LocalGame game)
    {
        string id = game.Definition.GameId, title = game.Definition.DisplayName;
        while (true)
        {
            try
            {
                await Task.Run(async () =>
                {
                    runtime.Service().EnsureIdle(game);
                    await runtime.CheckConnectionAsync(closing.Token);
                    await runtime.Service().BeforeLaunchAsync(game, closing.Token);
                });
                break;
            }
            catch (Exception error) when (!closing.IsCancellationRequested && IsConnectionError(error))
            {
                runtime.MarkConnectionFailed();
                WriteLog(runtime.Redactor.FormatError(error));
                ShowProgress(false); Draw();
                string reason = IsOffline(error) ? "Dropbox につながりません。" : runtime.Redactor.FormatError(error).Split('\n')[0];
                int answer = await overlays.AskAsync("最新のセーブを確認できませんでした", reason + "この PC のセーブは、そのまま残っています。", 2,
                    new Choice("もう一度つなぐ", "つながったら、いつもどおり最新のセーブで始めます。"),
                    new Choice("このまま始める", "この PC のセーブで始めます。遊んだ分は、つながったときに送ります。"),
                    new Choice("やめる", Quiet: true));
                if (answer == 2) return null;
                if (answer == 1) break;
                SetWork(id, "確認中", "もう一度つないでいます。");
            }
        }

        string? before = game.LastSnapshotId;
        SetWork(id, "プレイ中", "ゲームの終了を待っています。終わったら、セーブを自動で送ります。", progress: false);
        var started = DateTimeOffset.UtcNow;
        await Task.Run(() => runtime.Process.RunAsync(game, closing.Token));
        var played = DateTimeOffset.UtcNow - started;
        await Task.Run(() => runtime.PlayTime.RecordAsync(id, started, played, closing.Token));
        SetWork(id, "送信中", "セーブの書き込みを待って、Dropbox に送っています。");
        await Task.Run(() => runtime.Service().AfterExitAsync(game, closing.Token));
        return game.LastSnapshotId == before ? title + " を終えました。セーブは変わっていません。" : title + " のセーブを送りました。";
    }

    internal Task UploadAsync(GameEntry entry) => RunAsync("セーブを Dropbox に送っています。", async () =>
    {
        string? before = entry.Local!.LastSnapshotId;
        await Task.Run(async () => { await runtime.CheckConnectionAsync(closing.Token); await runtime.Service().UploadAsync(entry.Local, closing.Token); });
        return entry.Local.LastSnapshotId == before ? "送るセーブはありません。Dropbox と同じです。" : "この PC のセーブを送りました。";
    }, entry, "送信中", "オフラインのため、セーブを送れませんでした。");

    internal async Task DownloadAsync(GameEntry entry)
    {
        var latest = entry.Record.Where(r => r.Place != Place.Unknown && !r.LocalOnly).Select(r => (RecordRow?)r).FirstOrDefault();
        if (await overlays.AskAsync("クラウドの最新セーブを取り込みますか？", "この PC の今のセーブは、先に Dropbox へバックアップします。", 1,
            new Choice("取り込む", latest is null ? null : Words.Stamp(latest.At, DateTimeOffset.Now) + (latest.Place == Place.OtherPc ? " に、もう 1 台で保存したセーブ" : " に、この PC で保存したセーブ") + "に入れ替えます。"),
            new Choice("やめる", Quiet: true)) != 0) return;
        await RunAsync("バックアップしてから、セーブを取り込んでいます。", async () =>
        {
            await Task.Run(() => { runtime.Service().EnsureIdle(entry.Local!); return runtime.Service().DownloadAsync(entry.Local!, closing.Token); });
            return "クラウドの最新セーブを取り込みました。";
        }, entry, "取り込み中", "オフラインのため、セーブを取り込めませんでした。");
    }

    private async Task OpenBackupsAsync(GameEntry entry)
    {
        if (await overlays.AskAsync("バックアップは Dropbox にあります", "「アプリ」フォルダの中の Tsuzuri 用フォルダから、次の場所を開いてください。\nvnsave/games/" + entry.Id + "/backups", 1,
            new Choice("Dropbox を開く", "ブラウザで「アプリ」フォルダを開きます。"), new Choice("やめる", Quiet: true)) == 0) OpenFolder("https://www.dropbox.com/home/Apps");
    }

    // ---- registering ----

    internal async Task AddGameAsync(string? path = null)
    {
        if (!Ready || overlays.Any) return;
        if (!runtime.SignedIn)
        {
            if (await overlays.AskAsync("先に Dropbox につなぎます", "ゲームの登録とセーブは、Dropbox の中の Tsuzuri 用フォルダに置きます。", 1, new Choice("Dropbox につなぐ"), new Choice("やめる", Quiet: true)) != 0) return;
            await ConnectAsync();
            if (!runtime.SignedIn || !Ready) return;
        }
        path ??= PickGame("ゲームを選んでください");
        if (path is null) return;
        await RunAsync("ゲームとセーブの場所を調べています。", () => AddAsync(path));
    }

    private async Task<string?> AddAsync(string path)
    {
        var detected = await Task.Run(() => runtime.Detector.Detect(path));
        var identity = detected.Identity;
        var games = runtime.Repository.Library.Games;
        if (GameMatching.Registered(games, identity) is { } existing) throw new UserError("このゲームは、もう登録されています。\n" + existing.Definition.DisplayName + "\n" + existing.ExecutablePath);
        await Task.Run(async () => { await runtime.CheckConnectionAsync(closing.Token); await runtime.Catalog.RefreshAsync(closing.Token); });
        var (shared, certain) = GameMatching.Shared(runtime.Catalog.Games, games, identity);
        if (certain) return await SetUpAsync(shared[0], identity);
        var registered = GameMatching.PossiblyRegistered(games, identity).OrderBy(g => File.Exists(g.ExecutablePath)).ToArray();
        ShowProgress(false);
        if (shared.Length + registered.Length > 0)
        {
            // The wrong answer would mix two games' saves, so "another game" comes first and is the one Enter gives.
            Choice[] choices =
            [
                new("別のゲームとして登録する", "追加するゲーム: " + identity.DisplayName + "\n" + identity.ExecutablePath),
                .. shared.Select(g => new Choice("「" + g.DisplayName + "」と同じゲーム", "もう 1 台で登録したゲームです。そのセーブと、この PC のセーブを同期します。")),
                .. registered.Select(g => new Choice("「" + g.Definition.DisplayName + "」を、この場所に変える", (File.Exists(g.ExecutablePath) ? "この PC で登録済みです。" : "この PC で登録済みですが、元の場所に見つかりません。") + "セーブの記録は引き継ぎます。\n" + g.ExecutablePath)),
                new("やめる", Quiet: true)
            ];
            int answer = await overlays.AskAsync("登録済みのゲームと同じですか？", "実行ファイルの名前が同じゲームがあります。同じエンジンの別の作品でも名前は同じになるので、題名で確かめてください。", choices.Length - 1, choices);
            if (answer == choices.Length - 1) return null;
            if (answer > shared.Length) return await RelinkAsync(registered[answer - 1 - shared.Length], identity);
            if (answer > 0) return await SetUpAsync(shared[answer - 1], identity);
        }
        var probe = new LocalGame { Definition = new("", identity.DisplayName, "", "", "", []), ExecutablePath = identity.ExecutablePath, Locations = [] };
        var icon = await Task.Run(() => GameIcon.Load(probe));
        if (await Registration.AskAsync(overlays, detected, icon, PickFolder) is not { } answerForm) return null;
        ShowProgress(true);
        var locations = answerForm.Locations.Select((c, i) => new SaveLocation("save" + (i + 1), c.Path, c.Pattern)).ToArray();
        var definition = new CloudGame(Guid.NewGuid().ToString("N"), answerForm.Title, Path.GetFileName(identity.ExecutablePath), identity.ProductName,
            detected.Engine, locations.Select(l => runtime.Known.Describe(l.Id, l.Path, Path.GetDirectoryName(identity.ExecutablePath)!, l.Pattern)).ToArray());
        var game = new LocalGame { Definition = definition, ExecutablePath = identity.ExecutablePath, Arguments = identity.Arguments, WorkingDirectory = identity.WorkingDirectory, Locations = locations };
        await Task.Run(() => runtime.RegisterAsync(game, true, closing.Token));
        Reveal(definition.GameId);
        return definition.DisplayName + " を登録しました。";
    }

    private void Reveal(string id) { Search.Clear(); selectedId = id; Dispatcher.BeginInvoke(() => Games.ScrollIntoView(Games.SelectedItem)); }

    // A game of the other PC, from its page in the list.
    private async Task SetUpAsync(GameEntry entry)
    {
        if (await overlays.AskAsync("このゲームは、この PC のどこにありますか？", "「" + entry.Title + "」の実行ファイル（" + entry.Cloud.ExecutableName + "）を選ぶと、最新のセーブを取り込みます。この PC に今あるセーブは、先にバックアップします。", 1,
            new Choice("実行ファイルを選ぶ"), new Choice("やめる", Quiet: true)) != 0) return;
        if (PickGame(entry.Title + " の実行ファイルを選んでください") is not { } path) return;
        await RunAsync("ゲームとセーブの場所を確認しています。", async () =>
        {
            var identity = await IdentifyAsync(entry.Cloud, path);
            return identity is null ? null : await SetUpAsync(entry.Cloud, identity);
        }, entry, "設定中");
    }

    private async Task<string?> SetUpAsync(CloudGame cloud, GameIdentity identity)
    {
        if (runtime.Repository.Library.Games.Any(g => g.Definition.GameId == cloud.GameId)) throw new UserError("このゲームは、この PC で設定済みです。");
        if (Resolve(cloud, identity, null) is not { } locations) return null;
        var game = new LocalGame { Definition = cloud, ExecutablePath = identity.ExecutablePath, Arguments = identity.Arguments, WorkingDirectory = identity.WorkingDirectory, Locations = locations };
        await Task.Run(() => runtime.RegisterAsync(game, false, closing.Token));
        Reveal(cloud.GameId);
        return cloud.DisplayName + " を、この PC で遊べるようにしました。";
    }

    internal async Task RelinkAsync(GameEntry entry)
    {
        bool missing = entry.State == GameState.Missing;
        if (await overlays.AskAsync(missing ? "ゲームはどこに移しましたか？" : "ゲームの場所を変えますか？", "新しい場所の実行ファイル（" + entry.Cloud.ExecutableName + "）を選ぶと、セーブの記録はそのまま引き継ぎます。", 1,
            new Choice("実行ファイルを選ぶ", "今の登録: " + entry.Local!.ExecutablePath), new Choice("やめる", Quiet: true)) != 0) return;
        if (PickGame(entry.Title + " の新しい実行ファイルを選んでください") is not { } path) return;
        await RunAsync("ゲームとセーブの場所を確認しています。", async () =>
        {
            var identity = await IdentifyAsync(entry.Cloud, path);
            return identity is null ? null : await RelinkAsync(entry.Local, identity);
        }, entry, "設定中");
    }

    private async Task<string?> RelinkAsync(LocalGame existing, GameIdentity identity)
    {
        if (Resolve(existing.Definition, identity, existing.Locations) is not { } locations) return null;
        var updated = existing with { ExecutablePath = identity.ExecutablePath, Arguments = identity.Arguments, WorkingDirectory = identity.WorkingDirectory, Locations = locations };
        await Task.Run(() => runtime.RelinkAsync(existing, updated, closing.Token));
        icons.TryRemove(existing.ExecutablePath, out _);
        Reveal(updated.Definition.GameId);
        return updated.Definition.DisplayName + " の場所を更新しました。";
    }

    // The executable name must match. With a shared engine it fits every title, so a differing title is asked about.
    private async Task<GameIdentity?> IdentifyAsync(CloudGame game, string path)
    {
        var identity = (await Task.Run(() => runtime.Detector.Detect(path))).Identity;
        if (!game.ExecutableName.Equals(Path.GetFileName(identity.ExecutablePath), StringComparison.OrdinalIgnoreCase))
            throw new UserError("登録されている実行ファイルの名前（" + game.ExecutableName + "）と違います。\n" + identity.ExecutablePath);
        if (GameMatching.Compare(game, identity) == GameMatch.Same) return identity;
        return await overlays.AskAsync("同じゲームですか？", "選んだ実行ファイルの題名か製品名が、登録と違います。別のゲームだと、セーブが混ざります。", 0,
            new Choice("やめる", "登録は「" + game.DisplayName + "」のままにします。"),
            new Choice("同じゲームとして使う", "選んだゲーム: " + identity.DisplayName + "\n" + identity.ExecutablePath)) == 1 ? identity : null;
    }

    private SaveLocation[]? Resolve(CloudGame game, GameIdentity identity, SaveLocation[]? previous)
    {
        var found = new List<SaveLocation>();
        foreach (var location in game.Locations)
        {
            string? path = runtime.Known.Resolve(location, Path.GetDirectoryName(identity.ExecutablePath)!) ?? previous?.FirstOrDefault(p => p.Id == location.Id && Directory.Exists(p.Path))?.Path
                ?? PickFolder(game.DisplayName + " のセーブのフォルダを選んでください" + (location.Pattern is null ? "" : "（" + location.Pattern + " がある場所）"));
            if (path is null) return null;
            found.Add(new(location.Id, path, location.Pattern));
        }
        return found.ToArray();
    }

    internal async Task UnregisterAsync(GameEntry entry)
    {
        if (await overlays.AskAsync("この PC の登録を外しますか？", "「" + entry.Title + "」のセーブ、クラウドの記録、バックアップは消えません。あとで設定し直せます。", 0,
            new Choice("登録を残す"), new Choice("登録を外す", "この PC の一覧では「未設定」に戻ります。")) != 1) return;
        await RunAsync("登録を外しています。", async () =>
        {
            var (game, games) = (entry.Local!, runtime.Repository.Library.Games);
            if (runtime.Process.IsRunning(game.ExecutablePath)) throw new UserError("ゲームの起動中は、登録を外せません。");
            int index = games.IndexOf(game);
            if (index < 0) throw new UserError("対象のゲームが見つかりません。");
            games.RemoveAt(index);
            try { await runtime.Repository.SaveAsync(closing.Token); } catch { games.Insert(index, game); throw; }
            return entry.Title + " の登録を外しました。";
        });
    }

    private async Task ShowInfoAsync(GameEntry entry)
    {
        (string Name, string Text)[] facts =
        [
            ("エンジン", entry.Cloud.Engine is "" ? "不明" : entry.Cloud.Engine),
            ("ゲーム", entry.Local?.ExecutablePath ?? "この PC では未設定（" + entry.Cloud.ExecutableName + "）"),
            ("セーブ", string.Join("\n", entry.Local?.Locations.Select(LocationText) ?? entry.Cloud.Locations.Select(l => l.Base + "/" + l.RelativePath + (l.Pattern is null ? "" : "/" + l.Pattern)))),
            ("最後の同期", entry.Local?.LastSyncUtc is { } synced ? Words.Stamp(synced, DateTimeOffset.Now) : "まだ"),
            ("Dropbox", LocalRepository.RemoteGame(entry.Id)), ("版", "Tsuzuri " + Version)
        ];
        await overlays.ShowAsync<bool>(close =>
        {
            var title = new TextBlock { Text = entry.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 16) };
            title.SetResourceReference(TextBlock.FontFamilyProperty, "Heading");
            var table = new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
            foreach (var (name, text) in facts)
            {
                int row = table.RowDefinitions.Count;
                table.RowDefinitions.Add(new() { Height = GridLength.Auto });
                var label = new TextBlock { Text = name, Margin = new(0, 0, 20, 11) };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                var value = new TextBox { Text = text, Margin = new(0, 0, 0, 11), IsTabStop = false };
                value.SetResourceReference(StyleProperty, "Plain");
                TextBlock.SetLineHeight(value, 19);
                Grid.SetRow(label, row); Grid.SetRow(value, row); Grid.SetColumn(value, 1);
                table.Children.Add(label); table.Children.Add(value);
            }
            var copy = new Button { Content = "内容をコピー", Height = 44 };
            copy.SetResourceReference(StyleProperty, "More");
            copy.Click += (_, _) =>
            {
                try { Clipboard.SetText(entry.Title + "\r\n" + string.Join("\r\n", facts.Select(f => f.Name + ": " + f.Text.Replace("\n", "\r\n  ")))); copy.Content = "コピーしました"; }
                catch (System.Runtime.InteropServices.ExternalException) { copy.Content = "コピーできませんでした"; }
            };
            var done = new Button { Content = "閉じる", Height = 44, MinWidth = 120, FontSize = 15, Margin = new(8, 0, 0, 0) };
            done.SetResourceReference(StyleProperty, "Main");
            done.Click += (_, _) => close(true);
            done.Loaded += (_, _) => done.Focus();
            var panel = new Border
            {
                Width = 640, CornerRadius = new(8), Padding = new(32, 26, 32, 22),
                Child = new StackPanel { Children = { title, table, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0), Children = { copy, done } } } }
            };
            panel.SetResourceReference(Border.BackgroundProperty, "Page");
            return panel;
        }, false);
    }

    private static readonly string Version = (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MainWindow).Assembly)?.InformationalVersion ?? "").Split('+')[0];
}
