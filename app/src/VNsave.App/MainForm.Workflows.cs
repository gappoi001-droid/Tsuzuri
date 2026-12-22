using VNsave.Core;

namespace VNsave.App;

public sealed partial class MainForm
{
    private async Task LaunchAsync()
    {
        var game = RequireLocal();
        while (true)
        {
            try
            {
                await Task.Run(async () => { await runtime.CheckConnectionAsync(closing.Token); await runtime.Service().BeforeLaunchAsync(game, closing.Token); });
                break;
            }
            catch (Exception error) when (!closing.IsCancellationRequested && IsConnectionError(error))
            {
                var answer = OfflineDialog(runtime.Redactor.FormatError(error));
                if (answer == DialogResult.Cancel) { operationCanceled = true; return; }
                if (answer == DialogResult.Ignore) break;
            }
        }
        states[game.Definition.GameId] = "プレイ中"; RefreshRows(); SetActivity("プレイ中", game.Definition.DisplayName + " の終了を待っています。");
        var started = DateTimeOffset.UtcNow;
        await Task.Run(() => runtime.Process.RunAsync(game, closing.Token));
        var played = DateTimeOffset.UtcNow - started;
        await Task.Run(() => runtime.PlayTime.RecordAsync(game.Definition.GameId, started, played, closing.Token));
        states[game.Definition.GameId] = "同期中"; RefreshRows(); SetActivity("終了後の同期", "セーブの書き込みを待ち、アップロードしています。");
        await Task.Run(() => runtime.Service().AfterExitAsync(game, closing.Token));
    }

    // The network or Dropbox itself is unreachable, as opposed to a rejected sign-in that needs the user.
    private bool IsOffline(Exception error) => error is HttpRequestException || error is TaskCanceledException && !closing.IsCancellationRequested ||
        error is DropboxApiException { HttpStatus: 429 or >= 500 } || error is TokenEndpointException { HttpStatus: 429 or >= 500 };

    private static bool IsConnectionError(Exception error) => error is HttpRequestException or TokenEndpointException or TaskCanceledException or ConnectionUnavailableException ||
        error is DropboxApiException api && (api.HttpStatus is 401 or 403 or 429 || api.HttpStatus >= 500);

    private DialogResult OfflineDialog(string error)
    {
        using var dialog = new Form
        {
            Text = "クラウドに接続できません · Tsuzuri", Icon = UiTheme.AppIcon, ClientSize = new(560, 310), MinimumSize = new(520, 290),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = UiTheme.Font(),
            BackColor = UiTheme.Background, ForeColor = UiTheme.Ink, AutoScaleDimensions = new(96, 96), AutoScaleMode = AutoScaleMode.Dpi
        };
        UiTheme.Window(dialog);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(24, 22, 24, 20), ColumnCount = 1, RowCount = 5, BackColor = UiTheme.Background };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 52));

        var pill = new StatusPill
        {
            StatusText = "接続エラー", ShowDot = true, Margin = new(0, 0, 0, 8),
            CustomColors = () => (UiTheme.Amber, UiTheme.Current.AmberBack, UiTheme.Amber)
        };
        pill.ResizeToContent();
        layout.Controls.Add(pill, 0, 0);

        var heading = UiTheme.Label("最新のセーブを確認できませんでした", 14.5f, bold: true);
        heading.Margin = new(0, 0, 0, 6);
        layout.Controls.Add(heading, 0, 1);

        var desc = UiTheme.Label("同期せずに起動すると、この PC にあるセーブを使います。終了後のアップロードは通常どおり試みます。", 9.5f, UiTheme.Muted);
        desc.AutoSize = true;
        desc.MaximumSize = new(500, 0);
        desc.Margin = new(0, 0, 0, 12);
        layout.Controls.Add(desc, 0, 2);

        var errorCard = new RoundedCard { Dock = DockStyle.Fill, UseAltSurface = true, Padding = new(12, 10, 12, 10), CornerRadius = 10 };
        var errorBox = new TextBox
        {
            Text = error, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None, BackColor = UiTheme.SurfaceAlt, ForeColor = UiTheme.Ink,
            Font = UiTheme.Font(9f), AccessibleName = "接続エラーの詳細", TabStop = false
        };
        errorCard.Controls.Add(errorBox);
        layout.Controls.Add(errorCard, 0, 3);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new(0), Padding = new(0, 14, 0, 0), BackColor = Color.Transparent };
        foreach (var (text, answer, variant, width) in new[]
        {
            ("再試行", DialogResult.Retry, ButtonVariant.Primary, 114),
            ("同期せずに起動", DialogResult.Ignore, ButtonVariant.Secondary, 138),
            ("キャンセル", DialogResult.Cancel, ButtonVariant.Ghost, 100)
        })
        {
            var button = UiTheme.Button(text, variant);
            button.Size = new(width, 38);
            button.DialogResult = answer;
            button.Margin = new(8, 0, 0, 0);
            actions.Controls.Add(button);
            if (answer == DialogResult.Retry) dialog.AcceptButton = button;
            if (answer == DialogResult.Cancel) dialog.CancelButton = button;
        }
        layout.Controls.Add(actions, 0, 4);
        dialog.Controls.Add(layout);
        return dialog.ShowDialog(this);
    }

    private void ShowRegistrationInfoDialog(Row row)
    {
        using var dialog = new Form
        {
            Text = "登録情報 · Tsuzuri", Icon = UiTheme.AppIcon, ClientSize = new(620, 390), MinimumSize = new(540, 340),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = UiTheme.Font(),
            BackColor = UiTheme.Background, ForeColor = UiTheme.Ink, AutoScaleDimensions = new(96, 96), AutoScaleMode = AutoScaleMode.Dpi
        };
        UiTheme.Window(dialog);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(24, 22, 24, 20), ColumnCount = 1, RowCount = 4, BackColor = UiTheme.Background };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 52));

        var heading = UiTheme.Label(row.Cloud.DisplayName, 14.5f, bold: true);
        heading.MaximumSize = new(560, 0);
        heading.Margin = new(0, 0, 0, 4);
        layout.Controls.Add(heading, 0, 0);

        var sub = UiTheme.Label($"ゲーム ID: {row.Cloud.GameId}  ·  エンジン: {row.Cloud.Engine}", 8.5f, UiTheme.Muted);
        sub.Margin = new(0, 0, 0, 12);
        layout.Controls.Add(sub, 0, 1);

        string infoText =
            "実行ファイル\r\n" + (row.Local?.ExecutablePath ?? "この PC では未設定") +
            "\r\n\r\nセーブの保存先\r\n" + (row.Local is null
                ? string.Join("\r\n", row.Cloud.Locations.Select(l => $"{l.Id}: {l.Base}/{l.RelativePath}" + (l.Pattern is null ? "" : $" ({l.Pattern})")))
                : string.Join("\r\n", row.Local.Locations.Select(LocationText))) +
            "\r\n\r\nDropbox パス\r\n/vnsave/games/" + row.Cloud.GameId;

        var card = new RoundedCard { Dock = DockStyle.Fill, UseAltSurface = true, Padding = new(14, 12, 14, 12), CornerRadius = 10 };
        var box = new TextBox
        {
            Text = infoText, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None, BackColor = UiTheme.SurfaceAlt, ForeColor = UiTheme.Ink,
            Font = UiTheme.Font(9.2f), AccessibleName = "登録情報の詳細"
        };
        card.Controls.Add(box);
        layout.Controls.Add(card, 0, 2);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new(0), Padding = new(0, 14, 0, 0), BackColor = Color.Transparent };
        var close = UiTheme.Button("閉じる", ButtonVariant.Primary);
        close.Size = new(104, 38);
        close.DialogResult = DialogResult.OK;
        var copy = UiTheme.Button("内容をコピー", ButtonVariant.Secondary);
        copy.Size = new(126, 38);
        copy.Margin = new(0, 0, 8, 0);
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(infoText); copy.Text = "コピーしました"; copy.Invalidate(); }
            catch (System.Runtime.InteropServices.ExternalException) { }
        };
        actions.Controls.Add(close);
        actions.Controls.Add(copy);
        dialog.AcceptButton = close;
        dialog.CancelButton = close;
        layout.Controls.Add(actions, 0, 3);
        dialog.Controls.Add(layout);
        dialog.ShowDialog(this);
    }

    private string? PickExecutable(string? titleText = null)
    {
        using var dialog = new OpenFileDialog { Filter = "ゲーム実行ファイル・ショートカット|*.exe;*.lnk", Title = titleText ?? "ゲームを選んでください" };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private async Task AddGameAsync()
    {
        string? path = PickExecutable(); if (path is null) { operationCanceled = true; return; }
        await AddGameFromPathAsync(path);
    }

    private async Task AddGameFromPathAsync(string path)
    {
        var detected = await Task.Run(() => runtime.Detector.Detect(path));
        var identity = detected.Identity;
        var existing = GameMatching.Registered(runtime.Repository.Library.Games, identity);
        if (existing is not null) throw new UserError("同じゲームが登録されています。登録先: " + existing.ExecutablePath);
        await Task.Run(async () => { await runtime.CheckConnectionAsync(closing.Token); await runtime.Catalog.RefreshAsync(closing.Token); });
        var (shared, certain) = GameMatching.Shared(runtime.Catalog.Games, runtime.Repository.Library.Games, identity);
        if (certain) { await SetupAsync(shared[0], identity); return; }
        var registered = GameMatching.PossiblyRegistered(runtime.Repository.Library.Games, identity);
        if (shared.Length + registered.Length > 0)
        {
            var answer = AskSameGame(identity, shared, registered, out object? same);
            if (answer == DialogResult.Cancel) { operationCanceled = true; return; }
            if (same is CloudGame cloud) { await SetupAsync(cloud, identity); return; }
            if (same is LocalGame local)
            {
                await RelinkGameAsync(local, identity);
                if (!operationCanceled) { completedMessage = "登録済みのゲームの実行ファイルを更新しました。"; filter.SelectedIndex = 0; search.Clear(); }
                return;
            }
        }
        using var dialog = new RegistrationForm(detected);
        if (dialog.ShowDialog(this) != DialogResult.OK) { operationCanceled = true; return; }
        var locations = dialog.SelectedLocations.Select((c, i) => new SaveLocation("save" + (i + 1), c.Path, c.Pattern)).ToArray();
        var definition = new CloudGame(Guid.NewGuid().ToString("N"), dialog.DisplayName, Path.GetFileName(identity.ExecutablePath), identity.ProductName,
            detected.Engine, locations.Select(l => runtime.Known.Describe(l.Id, l.Path, Path.GetDirectoryName(identity.ExecutablePath)!, l.Pattern)).ToArray());
        var game = new LocalGame { Definition = definition, ExecutablePath = identity.ExecutablePath, Arguments = identity.Arguments, WorkingDirectory = identity.WorkingDirectory, Locations = locations };
        await Task.Run(() => runtime.RegisterAsync(game, true, closing.Token));
        filter.SelectedIndex = 0; search.Clear(); preferredSelection = game.Definition.GameId;
    }

    // Setting up the wrong game would put its saves over this one's, so "another game" is the default and the safe answer.
    // The chosen game is a CloudGame to set up on this PC, or a LocalGame whose executable is the one being added.
    private DialogResult AskSameGame(GameIdentity identity, CloudGame[] shared, LocalGame[] registered, out object? same)
    {
        using var dialog = new Form
        {
            Text = "同じゲームですか？ · Tsuzuri", Icon = UiTheme.AppIcon, ClientSize = new(600, 460), MinimumSize = new(560, 400),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = UiTheme.Font(),
            BackColor = UiTheme.Background, ForeColor = UiTheme.Ink, AutoScaleDimensions = new(96, 96), AutoScaleMode = AutoScaleMode.Dpi
        };
        UiTheme.Window(dialog);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(24, 22, 24, 20), ColumnCount = 1, RowCount = 6, BackColor = UiTheme.Background };
        for (int i = 0; i < 4; i++) layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 52));

        var heading = UiTheme.Label("登録済みのゲームと同じものですか？", 14.5f, bold: true);
        heading.Margin = new(0, 0, 0, 6);
        layout.Controls.Add(heading, 0, 0);
        var desc = UiTheme.Label("実行ファイル名と製品名が同じゲームがあります。同じエンジンの別の作品でも一致するので、題名で確かめてください。" +
            (shared.Length > 0 ? "\nクラウドのゲームを選ぶと、そのセーブとこの PC のセーブを同期します。" : "") +
            (registered.Length > 0 ? "\nこの PC で登録済みのゲームを選ぶと、実行ファイルの場所だけを変えて、同期の記録を引き継ぎます。" : ""), 9.5f, UiTheme.Muted);
        desc.MaximumSize = new(540, 0);
        desc.Margin = new(0, 0, 0, 14);
        layout.Controls.Add(desc, 0, 1);

        var adding = UiTheme.Label("追加するゲーム", 8.5f, UiTheme.Muted, bold: true);
        layout.Controls.Add(adding, 0, 2);
        var title = UiTheme.Label(identity.DisplayName + "\n" + identity.ExecutablePath, 9.5f);
        title.MaximumSize = new(540, 0);
        title.Margin = new(0, 2, 0, 14);
        layout.Controls.Add(title, 0, 3);

        var list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Margin = new(0, 2, 0, 0), BackColor = Color.Transparent };
        var choices = new List<RadioButton>();
        void AddGroup(string heading, IEnumerable<(string Text, string? Path, object Game)> games)
        {
            var label = UiTheme.Label(heading, 8.5f, UiTheme.Muted, bold: true);
            label.Margin = new(0, choices.Count == 0 ? 0 : 10, 0, 2);
            list.Controls.Add(label);
            foreach (var (text, path, game) in games)
            {
                var choice = new RadioButton
                {
                    Text = text, Tag = game, AutoSize = true, UseMnemonic = false, Checked = shared.Length + registered.Length == 1,
                    ForeColor = UiTheme.Ink, Font = UiTheme.Font(9.5f), Margin = new(2, 2, 0, path is null ? 4 : 0)
                };
                choices.Add(choice); list.Controls.Add(choice);
                if (path is null) continue;
                var place = UiTheme.Label(path, 8.5f, UiTheme.Muted);
                place.MaximumSize = new(490, 0);
                place.Margin = new(20, 0, 0, 6);
                place.Click += (_, _) => choice.Checked = true;
                list.Controls.Add(place);
            }
        }
        if (shared.Length > 0) AddGroup("クラウドにあるゲーム（この PC では未設定）", shared.Select(g => (g.DisplayName, (string?)null, (object)g)));
        // A game whose executable is gone is the likely one, so it comes first.
        if (registered.Length > 0) AddGroup("この PC で登録済みのゲーム", registered.OrderBy(g => File.Exists(g.ExecutablePath)).Select(g =>
            (g.Definition.DisplayName + (File.Exists(g.ExecutablePath) ? "" : "（元の場所に見つかりません）"), (string?)g.ExecutablePath, (object)g)));
        layout.Controls.Add(list, 0, 4);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new(0), Padding = new(0, 14, 0, 0), BackColor = Color.Transparent };
        var other = UiTheme.Button("別のゲームとして登録", ButtonVariant.Primary); other.Size = new(178, 38); other.DialogResult = DialogResult.No;
        var match = UiTheme.Button("選んだゲームと同じ", ButtonVariant.Secondary); match.Size = new(164, 38); match.DialogResult = DialogResult.Yes;
        var cancel = UiTheme.Button("キャンセル", ButtonVariant.Ghost); cancel.Size = new(100, 38); cancel.DialogResult = DialogResult.Cancel;
        foreach (var button in new[] { other, match, cancel }) { button.Margin = new(8, 0, 0, 0); actions.Controls.Add(button); }
        void UpdateMatch() => match.Enabled = choices.Any(c => c.Checked);
        foreach (var choice in choices) choice.CheckedChanged += (_, _) => UpdateMatch();
        UpdateMatch();
        layout.Controls.Add(actions, 0, 5);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = other;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => other.Focus();

        var answer = dialog.ShowDialog(this);
        same = answer == DialogResult.Yes ? choices.First(c => c.Checked).Tag : null;
        return answer is DialogResult.Yes or DialogResult.No ? answer : DialogResult.Cancel;
    }

    // The executable name is checked by the callers; with a shared engine it fits every title, so a differing title is asked about.
    private bool ConfirmTitle(CloudGame game, GameIdentity identity) => GameMatching.Compare(game, identity) == GameMatch.Same ||
        MessageBox.Show(this, "選んだ実行ファイルの題名か製品名が、登録と違います。\n\n登録名: " + game.DisplayName + "\n選んだゲーム: " + identity.DisplayName + "\n" + identity.ExecutablePath +
            "\n\n同じゲームとして使いますか？ 別のゲームだと、セーブが混ざります。", "ゲームの確認", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK;

    private async Task SetupAsync(CloudGame cloud, GameIdentity? identity = null)
    {
        if (runtime.Repository.Library.Games.Any(g => g.Definition.GameId == cloud.GameId)) throw new UserError("この PC では設定済みです。");
        bool picked = identity is null;
        if (identity is null)
        {
            string? selected = PickExecutable(cloud.DisplayName + " の実行ファイルを選んでください");
            if (selected is null) { operationCanceled = true; return; }
            identity = (await Task.Run(() => runtime.Detector.Detect(selected))).Identity;
        }
        if (!cloud.ExecutableName.Equals(Path.GetFileName(identity.ExecutablePath), StringComparison.OrdinalIgnoreCase))
            throw new UserError("クラウドに登録された実行ファイル名（" + cloud.ExecutableName + "）と一致しません。");
        if (picked && !ConfirmTitle(cloud, identity)) { operationCanceled = true; return; }
        var locations = ResolveLocations(cloud, identity);
        if (locations is null) { operationCanceled = true; return; }
        var game = new LocalGame
        {
            Definition = cloud, ExecutablePath = identity.ExecutablePath, Arguments = identity.Arguments,
            WorkingDirectory = identity.WorkingDirectory, Locations = locations
        };
        await Task.Run(() => runtime.RegisterAsync(game, false, closing.Token));
        filter.SelectedIndex = 0; search.Clear(); preferredSelection = game.Definition.GameId;
    }

    private async Task RelinkGameAsync()
    {
        var existing = Selected?.Local ?? throw new UserError("この PC で設定済みのゲームを選んでください。");
        if (runtime.Process.IsRunning(existing.ExecutablePath)) throw new UserError("ゲームの起動中は実行ファイルを変更できません。");
        string? selected = PickExecutable(existing.Definition.DisplayName + " の新しい実行ファイルを選んでください");
        if (selected is null) { operationCanceled = true; return; }
        var identity = (await Task.Run(() => runtime.Detector.Detect(selected))).Identity;
        if (!existing.Definition.ExecutableName.Equals(Path.GetFileName(identity.ExecutablePath), StringComparison.OrdinalIgnoreCase))
            throw new UserError("登録された実行ファイル名（" + existing.Definition.ExecutableName + "）と一致しません。");
        if (!ConfirmTitle(existing.Definition, identity)) { operationCanceled = true; return; }
        await RelinkGameAsync(existing, identity);
    }

    private async Task RelinkGameAsync(LocalGame existing, GameIdentity identity)
    {
        var locations = ResolveLocations(existing.Definition, identity, existing.Locations);
        if (locations is null) { operationCanceled = true; return; }
        var updated = existing with
        {
            ExecutablePath = identity.ExecutablePath,
            Arguments = identity.Arguments,
            WorkingDirectory = identity.WorkingDirectory,
            Locations = locations
        };
        icons.Remove(existing.ExecutablePath);
        await Task.Run(() => runtime.RelinkAsync(existing, updated, closing.Token));
        preferredSelection = updated.Definition.GameId;
    }

    private SaveLocation[]? ResolveLocations(CloudGame cloud, GameIdentity identity, SaveLocation[]? previous = null)
    {
        var locations = new List<SaveLocation>();
        string installDir = Path.GetDirectoryName(identity.ExecutablePath)!;
        foreach (var location in cloud.Locations)
        {
            string? path = runtime.Known.Resolve(location, installDir);
            if (path is null)
            {
                string? fallback = previous?.FirstOrDefault(p => p.Id == location.Id && Directory.Exists(p.Path))?.Path;
                if (fallback is not null)
                {
                    path = fallback;
                }
                else
                {
                    using var picker = new FolderBrowserDialog
                    {
                        Description = cloud.DisplayName + " の保存先 " + location.Id + (location.Pattern is null ? "" : "（" + location.Pattern + " があるフォルダ）") + " を選んでください",
                        UseDescriptionForTitle = true
                    };
                    if (picker.ShowDialog(this) != DialogResult.OK) return null;
                    path = picker.SelectedPath;
                }
            }
            locations.Add(new(location.Id, path, location.Pattern));
        }
        return locations.ToArray();
    }
}
