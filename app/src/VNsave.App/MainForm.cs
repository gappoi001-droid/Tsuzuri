using System.Diagnostics;
using VNsave.Core;

namespace VNsave.App;

public sealed partial class MainForm : Form
{
    private enum SortOrderMode { Recent, Name, PlayTime }
    private sealed record Row(CloudGame Cloud, LocalGame? Local, string Status, PlayTotal? Play, bool ExeExists, bool IsRunning);

    private readonly AppRuntime runtime;
    private readonly CancellationTokenSource closing = new();
    // Read from this assembly rather than Application.ProductVersion, which reports whichever executable hosts the form.
    private static readonly string AppVersion = (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(
        typeof(MainForm).Assembly)?.InformationalVersion ?? "").Split('+')[0];

    private readonly LibraryGrid grid = new() { ReadOnly = true, AccessibleName = "ゲームライブラリ" };
    private readonly SegmentedControl filter = new() { AccessibleName = "表示するゲーム" };
    private readonly StyledTextBox search = new() { ShowSearchIcon = true, ShowClearButton = true, PlaceholderText = "ゲームを検索…", AccessibleName = "ゲームを検索" };
    private readonly RoundedButton sortButton = UiTheme.Button("最近プレイ順", ButtonVariant.Secondary, UiIcon.Sort);
    private readonly Label countLabel = UiTheme.Label("", 8.5f, UiTheme.Muted);
    private readonly StatusPill libraryCountPill = new() { StatusText = "0", ShowDot = false, NeutralChip = true };
    private readonly StatusPill versionPill = new() { StatusText = "v" + AppVersion, ShowDot = false, NeutralChip = true };
    private readonly StatusPill activityPill = new() { StatusText = "準備中", ShowDot = true };
    private readonly Label result = UiTheme.Label("ライブラリを読み込んでいます…", 9.5f, UiTheme.Muted);
    private readonly Label title = UiTheme.Label("ゲームを追加しましょう", 16.5f, bold: true);
    private readonly StatusPill badge = new() { StatusText = "未選択", ShowDot = true };
    private readonly StatusPill engineChip = new() { StatusText = "ライブラリ", ShowDot = false, NeutralChip = true };
    private readonly CalloutBanner hintBanner = new();
    private readonly StatTile playTimeTile = new() { Caption = "総プレイ時間", Value = "—", Emphasize = true };
    private readonly StatTile lastPlayedTile = new() { Caption = "最終プレイ", Value = "—" };
    private readonly StatTile lastSyncTile = new() { Caption = "最終同期", Value = "—" };
    private readonly Label savePathsHeading = UiTheme.Label("この PC の保存先", 8.5f, UiTheme.Muted, true);
    private readonly TableLayoutPanel savePathStack = new() { ColumnCount = 1, RowCount = 0, Dock = DockStyle.Top, AutoSize = true, Margin = new(0), BackColor = Color.Transparent };
    private readonly Label exePathHeading = UiTheme.Label("実行ファイル", 8.5f, UiTheme.Muted, true);
    private readonly PathRowControl exePathRow = new() { Dock = DockStyle.Top };
    private readonly RoundedButton relinkInline = UiTheme.Button("実行ファイルを再指定…", ButtonVariant.Soft, UiIcon.Folder);
    private readonly Panel detailScroll = new() { Dock = DockStyle.Fill, BackColor = UiTheme.Surface, AutoScroll = true, Margin = new(0) };
    private readonly GameGlyph glyph = new();
    private readonly RoundedButton launch = UiTheme.Button("ゲームを起動", ButtonVariant.Primary, UiIcon.Play);
    private readonly RoundedButton add = UiTheme.Button("ゲームを追加", ButtonVariant.Primary, UiIcon.Plus);
    private readonly RoundedButton connection = UiTheme.Button("Dropbox に接続", ButtonVariant.Secondary);
    private readonly RoundedButton saveActions = UiTheme.Button("セーブの操作", ButtonVariant.Secondary);
    private readonly RoundedButton more = UiTheme.Button("その他", ButtonVariant.Secondary);
    private readonly RoundedButton refresh = UiTheme.Button("更新", ButtonVariant.Secondary, UiIcon.Refresh);
    private readonly RoundedButton errorDetails = UiTheme.Button("詳細", ButtonVariant.Ghost);
    private readonly RoundedButton openLog = UiTheme.Button("ログ", ButtonVariant.Ghost);
    private readonly RoundedButton theme = UiTheme.Button("", ButtonVariant.Secondary, UiIcon.Moon);
    private readonly RoundedButton emptyAction = UiTheme.Button("ゲームを追加", ButtonVariant.Primary, UiIcon.Plus);
    private readonly ContextMenuStrip saveMenu = UiTheme.Menu();
    private readonly ContextMenuStrip moreMenu = UiTheme.Menu();
    private readonly ContextMenuStrip accountMenu = UiTheme.Menu();
    private readonly ContextMenuStrip sortMenu = UiTheme.Menu();
    private readonly ContextMenuStrip rowMenu = UiTheme.Menu();
    private readonly ToolStripMenuItem upload = new("この PC のセーブをアップロード");
    private readonly ToolStripMenuItem download = new("クラウドの最新セーブをダウンロード…");
    private readonly ToolStripMenuItem backups = new("Dropbox のバックアップを開く");
    private readonly ToolStripMenuItem relink = new("実行ファイルを変更…");
    private readonly ToolStripMenuItem unregister = new("この PC の登録を解除…");
    private readonly ToolStripMenuItem openFolder = new("ゲームフォルダを開く");
    private readonly ToolStripMenuItem openSaves = new("セーブデータのフォルダを開く");
    private readonly ToolTip tips = new() { AutoPopDelay = 20000, InitialDelay = 350, ReshowDelay = 100 };
    private readonly SmoothProgressBar progress = new() { Dock = DockStyle.Top };
    private readonly Panel empty = new() { Dock = DockStyle.Fill, BackColor = UiTheme.Surface, Visible = false };
    private readonly Label emptyTitle = UiTheme.Label("まだゲームがありません", 14, bold: true);
    private readonly Label emptyHint = UiTheme.Label("「ゲームを追加」または .exe / .lnk のドロップで登録できます。", 9.5f, UiTheme.Muted);

    private readonly Dictionary<string, string> states = [];
    private readonly Dictionary<string, Image?> icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Row> rows = [];
    private bool busy, initialized, rebuilding, operationCanceled;
    private string? lastError, preferredSelection, completedMessage;
    private SortOrderMode sortMode = SortOrderMode.Recent;
    private int hoveredRow = -1;
    private bool hoveredAction;
    private Func<Color> accountDot = () => UiTheme.Muted;
    private Row? Selected => grid.CurrentRow?.Tag as Row;

    public MainForm(AppRuntime runtime)
    {
        this.runtime = runtime;
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Font = UiTheme.Font(); ForeColor = UiTheme.Ink; BackColor = UiTheme.Background; UiTheme.Window(this);
        Text = "Tsuzuri · " + AppVersion; Icon = UiTheme.AppIcon; ClientSize = new(1180, 760); MinimumSize = new(980, 660);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        RestoreWindowState();
        BuildLayout(); ConfigureActions();

        filter.SelectedIndexChanged += (_, _) => FilterRows();
        search.TextChanged += (_, _) => FilterRows();
        grid.CurrentCellChanged += (_, _) => { if (!rebuilding) { preferredSelection = Selected?.Cloud.GameId; UpdateButtons(); } };
        grid.CellDoubleClick += async (_, e) => { if (e.RowIndex >= 0 && launch.Enabled) await PrimaryAsync(); };
        grid.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; if (launch.Enabled) await PrimaryAsync(); } };
        grid.CellPainting += PaintCell;
        grid.CellMouseEnter += (_, e) => UpdateHover(e.RowIndex, e.ColumnIndex == 3);
        grid.CellMouseMove += (_, e) =>
        {
            bool overAction = e.RowIndex >= 0 && e.ColumnIndex == grid.Columns["action"]!.Index;
            UpdateHover(e.RowIndex, overAction);
            grid.Cursor = overAction && grid.Rows[e.RowIndex].Tag is Row row && RowAction(row).Enabled ? Cursors.Hand : Cursors.Default;
        };
        grid.MouseLeave += (_, _) => { UpdateHover(-1, false); grid.Cursor = Cursors.Default; };
        grid.MouseDown += OnGridMouseDown;

        DragEnter += (_, e) =>
        {
            if (initialized && !busy && DroppedGamePath(e.Data) is not null) e.Effect = DragDropEffects.Copy;
            else e.Effect = DragDropEffects.None;
        };
        DragDrop += async (_, e) =>
        {
            if (initialized && !busy && DroppedGamePath(e.Data) is { } path)
                await RunAsync(() => AddGameFromPathAsync(path), "ゲームを登録しました。", "ゲームを登録しています…");
        };

        Shown += async (_, _) =>
        {
            await RunAsync(async () =>
            {
                try { await Task.Run(() => runtime.InitializeAsync(closing.Token)); }
                finally { initialized = runtime.Ready; }
            }, "ライブラリを読み込みました。", "ライブラリを読み込んでいます…",
                offlineMessage: "オフラインです。この PC のセーブで遊べます。つながったら自動で同期します。");
            if (IsDisposed) return;
            // Already running, or the registrations could not be read: the error was shown, and nothing here may run on an empty library.
            if (!runtime.Ready) { Close(); return; }
            grid.Focus(); detailScroll.AutoScrollPosition = Point.Empty;
        };
        FormClosing += (_, e) =>
        {
            if (busy && MessageBox.Show(this, "現在の処理を中断して Tsuzuri を閉じますか？\nゲームは終了しませんが、終了後の自動アップロードも停止します。", "処理中です", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            { e.Cancel = true; return; }
            if (runtime.Ready) SaveWindowState();
            closing.Cancel();
        };
        UpdateButtons();
    }

    private static string? DroppedGamePath(IDataObject? data)
    {
        if (data?.GetDataPresent(DataFormats.FileDrop) != true) return null;
        if (data.GetData(DataFormats.FileDrop) is not string[] files || files.Length != 1) return null;
        string path = files[0];
        return File.Exists(path) && (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) ? path : null;
    }

    private void UpdateHover(int rowIndex, bool overAction)
    {
        if (hoveredRow == rowIndex && hoveredAction == overAction) return;
        int prev = hoveredRow;
        hoveredRow = rowIndex;
        hoveredAction = overAction;
        if (prev >= 0 && prev < grid.RowCount) grid.InvalidateRow(prev);
        if (rowIndex >= 0 && rowIndex < grid.RowCount) grid.InvalidateRow(rowIndex);
    }

    private void OnGridMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right) return;
        var hit = grid.HitTest(e.X, e.Y);
        if (hit.RowIndex < 0 || hit.RowIndex >= grid.RowCount) return;
        grid.CurrentCell = grid.Rows[hit.RowIndex].Cells["name"];
        if (grid.Rows[hit.RowIndex].Tag is not Row row) return;
        RebuildRowMenu(row);
        rowMenu.Show(grid, e.Location);
    }

    private void RebuildRowMenu(Row row)
    {
        rowMenu.Items.Clear();
        bool available = initialized && !busy;
        bool idle = row.Local is not null && row.ExeExists && !row.IsRunning;

        if (row.Local is null)
        {
            var setupItem = new ToolStripMenuItem("この PC で設定…") { Enabled = available };
            setupItem.Click += async (_, _) => await PrimaryAsync();
            rowMenu.Items.Add(setupItem);
        }
        else
        {
            var playItem = new ToolStripMenuItem("▶  ゲームを起動") { Enabled = available && idle };
            playItem.Click += async (_, _) => await PrimaryAsync();
            rowMenu.Items.Add(playItem);

            if (!row.ExeExists)
            {
                var relinkItem = new ToolStripMenuItem("実行ファイルを再指定…") { Enabled = available };
                relinkItem.Click += async (_, _) => await RunAsync(RelinkGameAsync, "実行ファイルを更新しました。", "実行ファイルを確認しています…");
                rowMenu.Items.Add(relinkItem);
            }

            rowMenu.Items.Add(new ToolStripSeparator());

            var openSaveItem = new ToolStripMenuItem("セーブデータのフォルダを開く");
            if (row.Local.Locations is [var single])
                openSaveItem.Click += (_, _) => OpenSaveFolder(single);
            else
            {
                foreach (var loc in row.Local.Locations)
                    openSaveItem.DropDownItems.Add(new ToolStripMenuItem(LocationText(loc), null, (_, _) => OpenSaveFolder(loc)));
            }
            rowMenu.Items.Add(openSaveItem);

            var openGameItem = new ToolStripMenuItem("ゲームフォルダを開く") { Enabled = Directory.Exists(Path.GetDirectoryName(row.Local.ExecutablePath)) };
            openGameItem.Click += (_, _) => OpenGameFolder(row.Local);
            rowMenu.Items.Add(openGameItem);

            rowMenu.Items.Add(new ToolStripSeparator());

            var upItem = new ToolStripMenuItem("この PC のセーブをアップロード") { Enabled = available && idle };
            upItem.Click += (_, _) => upload.PerformClick();
            var downItem = new ToolStripMenuItem("クラウドの最新セーブをダウンロード…") { Enabled = available && idle };
            downItem.Click += (_, _) => download.PerformClick();
            rowMenu.Items.Add(upItem);
            rowMenu.Items.Add(downItem);
        }

        rowMenu.Items.Add(new ToolStripSeparator());
        var backupItem = new ToolStripMenuItem("Dropbox のバックアップを開く") { Enabled = available };
        backupItem.Click += (_, _) => backups.PerformClick();
        rowMenu.Items.Add(backupItem);

        if (row.Local is not null)
        {
            var unregItem = new ToolStripMenuItem("この PC の登録を解除…") { Enabled = available && !row.IsRunning, ForeColor = UiTheme.Red };
            unregItem.Click += (_, _) => unregister.PerformClick();
            rowMenu.Items.Add(unregItem);
        }
        UiTheme.ApplyMenuTheme(rowMenu);
    }

    private void ConfigureActions()
    {
        add.Click += async (_, _) => await RunAsync(AddGameAsync, "ゲームを登録しました。", "ゲームを登録しています…");
        launch.Click += async (_, _) => await PrimaryAsync();
        refresh.Click += async (_, _) => await RefreshCloudAsync();
        relinkInline.Click += async (_, _) => await RunAsync(RelinkGameAsync, "実行ファイルを更新しました。", "実行ファイルを確認しています…");
        emptyAction.Click += async (_, _) =>
        {
            if (rows.Count == 0) await RunAsync(AddGameAsync, "ゲームを登録しました。", "ゲームを登録しています…");
            else { search.Clear(); filter.SelectedIndex = 0; }
        };

        connection.Click += async (_, _) =>
        {
            if (runtime.AccountName is not null || runtime.ConnectionFailed) accountMenu.Show(connection, new Point(0, connection.Height + 4));
            else await RunAsync(() => runtime.ConnectAsync(closing.Token), "Dropbox に接続しました。", "ブラウザで Dropbox の接続を完了してください…");
        };
        accountMenu.Items.Add("接続とライブラリを更新", null, async (_, _) => await RefreshCloudAsync());
        accountMenu.Items.Add(new ToolStripSeparator());
        var disconnectItem = new ToolStripMenuItem("Dropbox の接続を解除…") { ForeColor = UiTheme.Red };
        disconnectItem.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, "Dropbox との接続を解除しますか？", "接続を解除", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                await RunAsync(() => runtime.DisconnectAsync(closing.Token), "Dropbox の接続を解除しました。", "接続設定を変更しています…");
        };
        accountMenu.Items.Add(disconnectItem);

        // Sort menu
        void AddSortOption(string text, SortOrderMode mode)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += (_, _) => { sortMode = mode; UpdateSortLabel(); FilterRows(); };
            sortMenu.Items.Add(item);
        }
        AddSortOption("最近プレイした順", SortOrderMode.Recent);
        AddSortOption("名前順", SortOrderMode.Name);
        AddSortOption("プレイ時間が長い順", SortOrderMode.PlayTime);
        sortMenu.ShowCheckMargin = true;
        sortMenu.Opening += (_, _) =>
        {
            for (int i = 0; i < sortMenu.Items.Count; i++)
                if (sortMenu.Items[i] is ToolStripMenuItem mi) mi.Checked = i == (int)sortMode;
        };
        sortButton.ShowChevron = true;
        sortButton.Click += (_, _) => sortMenu.Show(sortButton, new Point(0, sortButton.Height + 4));

        upload.Click += async (_, _) => await RunAsync(async () =>
        {
            var game = RequireLocal();
            await Task.Run(async () => { await runtime.CheckConnectionAsync(closing.Token); await runtime.Service().UploadAsync(game, closing.Token); });
        }, "この PC のセーブをアップロードしました。", "セーブをアップロードしています…", true);
        download.Click += async (_, _) =>
        {
            if (Selected is not { } row || MessageBox.Show(this, row.Cloud.DisplayName + " の最新セーブをダウンロードしますか？\n現在のセーブは先にバックアップされます。", "最新セーブをダウンロード", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            await RunAsync(async () => { var game = RequireLocal(); await Task.Run(() => runtime.Service().DownloadAsync(game, closing.Token)); }, "クラウドの最新セーブを適用しました。", "セーブをバックアップしてダウンロードしています…", true);
        };
        backups.Click += async (_, _) => await RunAsync(() =>
        {
            var row = Selected ?? throw new UserError("ゲームを選んでください。");
            MessageBox.Show(this, row.Cloud.DisplayName + " のバックアップは、Dropbox の「アプリ」フォルダ内の Tsuzuri 用フォルダにある\n" +
                "vnsave/games/" + row.Cloud.GameId + "/backups にあります。", "バックアップの場所");
            Process.Start(new ProcessStartInfo("https://www.dropbox.com/home/Apps") { UseShellExecute = true }); return Task.CompletedTask;
        }, "Dropbox のバックアップ用フォルダを開きました。", "バックアップを開いています…");

        relink.Click += async (_, _) => await RunAsync(RelinkGameAsync, "実行ファイルを更新しました。", "実行ファイルを確認しています…");
        unregister.ForeColor = UiTheme.Red;
        unregister.Click += async (_, _) => await RunAsync(async () =>
        {
            var game = Selected?.Local ?? throw new UserError("この PC で設定済みのゲームを選んでください。");
            if (runtime.Process.IsRunning(game.ExecutablePath)) throw new UserError("ゲームの起動中は登録を解除できません。");
            if (MessageBox.Show(this, game.Definition.DisplayName + " をこの PC の登録から外しますか？\nセーブ・クラウドの履歴・バックアップは残ります。", "この PC の登録を解除", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) { operationCanceled = true; return; }
            runtime.Repository.Library.Games.Remove(game);
            try { await runtime.Repository.SaveAsync(closing.Token); } catch { runtime.Repository.Library.Games.Add(game); throw; }
        }, "この PC の登録を解除しました。", "ゲームの登録を変更しています…");

        saveMenu.Items.AddRange([upload, download, new ToolStripSeparator(), backups]);

        openFolder.Click += (_, _) => { if (Selected?.Local is { } game) OpenGameFolder(game); };
        openSaves.Click += (_, _) => { if (Selected?.Local?.Locations is [var only]) OpenSaveFolder(only); };
        moreMenu.Opening += (_, _) =>
        {
            openSaves.DropDownItems.Clear();
            if (Selected?.Local?.Locations is not { Length: > 1 } locations) return;
            foreach (var location in locations)
                openSaves.DropDownItems.Add(new ToolStripMenuItem(LocationText(location), null, (_, _) => OpenSaveFolder(location)));
            UiTheme.ApplyMenuTheme(moreMenu);
        };
        moreMenu.Items.Add(openFolder);
        moreMenu.Items.Add(openSaves);
        moreMenu.Items.Add(relink);
        moreMenu.Items.Add("登録情報を見る…", null, (_, _) => { if (Selected is { } row) ShowRegistrationInfoDialog(row); });
        moreMenu.Items.Add(new ToolStripSeparator());
        moreMenu.Items.Add(unregister);

        saveActions.ShowChevron = true;
        more.ShowChevron = true;
        saveActions.Click += (_, _) => saveMenu.Show(saveActions, new Point(0, saveActions.Height + 4));
        more.Click += (_, _) => moreMenu.Show(more, new Point(0, more.Height + 4));

        exePathRow.Click += (_, _) => { if (Selected?.Local is { } game && exePathRow.Clickable) OpenGameFolder(game); };
        errorDetails.Click += (_, _) => { if (lastError is not null) MessageBox.Show(this, lastError, "処理の詳細", MessageBoxButtons.OK, MessageBoxIcon.Information); };
        openLog.Click += (_, _) => OpenActivityLog();

        tips.SetToolTip(refresh, "Dropbox の一覧・プレイ時間を更新し、未送信セーブを再送 · F5");
        tips.SetToolTip(add, "ゲームを登録 · Ctrl+N（ウィンドウへ .exe / .lnk をドロップでも追加可能）");
        tips.SetToolTip(launch, "一覧の「▶ 起動」、Enter、ダブルクリックでも起動できます。");
        tips.SetToolTip(saveActions, "手動アップロード・ダウンロード・バックアップ");
        tips.SetToolTip(search, "タイトルやエンジン名で絞り込み · Ctrl+F");
        tips.SetToolTip(sortButton, "並び順を切り替え");
        tips.SetToolTip(openLog, "動作ログ (logs\\vnsave.log) を開く");

        grid.CellClick += async (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != grid.Columns["action"]!.Index || grid.Rows[e.RowIndex].Tag is not Row row || !RowAction(row).Enabled) return;
            grid.CurrentCell = grid.Rows[e.RowIndex].Cells["name"];
            if (launch.Enabled) await PrimaryAsync();
        };

        theme.Click += (_, _) =>
        {
            var previous = UiTheme.Current;
            UiTheme.Toggle(runtime.Repository.Root);
            UiTheme.Restyle(this, previous);
            foreach (var menu in new[] { saveMenu, moreMenu, accountMenu, sortMenu, rowMenu }) UiTheme.Restyle(menu, previous);
            ShowThemeChoice();
            UpdateButtons();
        };
        ShowThemeChoice();
        UpdateSortLabel();
    }

    private void ShowThemeChoice()
    {
        theme.Glyph = UiTheme.Dark ? UiIcon.Sun : UiIcon.Moon;
        theme.AccessibleName = UiTheme.Dark ? "ライトモードにする" : "ダークモードにする";
        tips.SetToolTip(theme, theme.AccessibleName);
        theme.Invalidate();
    }

    private void UpdateSortLabel()
    {
        sortButton.Text = sortMode switch
        {
            SortOrderMode.Name => "名前順",
            SortOrderMode.PlayTime => "プレイ時間順",
            _ => "最近プレイ順"
        };
        sortButton.Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5) { if (refresh.Enabled) refresh.PerformClick(); return true; }
        if (keyData == (Keys.Control | Keys.N)) { if (add.Enabled) add.PerformClick(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { search.FocusInput(selectAll: true); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async Task RefreshCloudAsync() => await RunAsync(async () =>
    {
        await Task.Run(async () =>
        {
            await runtime.CheckConnectionAsync(closing.Token);
            await runtime.RetryPendingAllAsync(closing.Token);
            await runtime.Catalog.RefreshAsync(closing.Token);
        });
    }, "ライブラリとプレイ時間を更新しました。", "Dropbox のライブラリを確認しています…");

    private async Task PrimaryAsync()
    {
        if (Selected is not { } row) await RunAsync(AddGameAsync, "ゲームを登録しました。", "ゲームを登録しています…");
        else if (row.Local is null) await RunAsync(() => SetupAsync(row.Cloud), "この PC で設定しました。", "この PC のゲームを設定しています…");
        else await RunAsync(LaunchAsync, "プレイ記録とセーブを同期しました。", "起動前に最新のセーブを確認しています…", true,
            "オフラインのため、セーブは未送信としてこの PC に残しました。つながったら自動で送ります。");
    }

    private async Task RunAsync(Func<Task> action, string message, string processing, bool gameOperation = false, string? offlineMessage = null)
    {
        if (busy) return;
        busy = true; lastError = completedMessage = null; operationCanceled = false;
        var selected = gameOperation ? Selected?.Local : null;
        if (selected is not null) states[selected.Definition.GameId] = "同期中";
        SetActivity("処理中", processing); UpdateButtons();
        try
        {
            RefreshRows();
            await action();
            if (selected is not null && !operationCanceled) runtime.Errors.Remove(selected.Definition.GameId);
            SetActivity(operationCanceled ? "待機中" : "完了", operationCanceled ? "操作をキャンセルしました。" : completedMessage ?? message);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception error) when (offlineMessage is not null && IsOffline(error))
        {
            runtime.MarkConnectionFailed(); SetActivity("オフライン", offlineMessage, warning: true);
            try { runtime.Log.Write(runtime.Redactor.FormatError(error)); } catch (IOException) { }
        }
        catch (Exception error)
        {
            string messageText = runtime.Redactor.FormatError(error);
            if (IsOffline(error)) runtime.MarkConnectionFailed();
            if (selected is not null) runtime.Errors[selected.Definition.GameId] = messageText;
            lastError = messageText; SetActivity("要確認", messageText, error: true);
            try { runtime.Log.Write(messageText); } catch (IOException) { }
            if (!IsDisposed && !closing.IsCancellationRequested) MessageBox.Show(this, messageText, "処理を完了できませんでした", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (selected is not null) states.Remove(selected.Definition.GameId);
            busy = false;
            if (!IsDisposed) { progress.Active = false; RefreshRows(); }
        }
    }

    private void SetActivity(string stage, string message, bool error = false, bool warning = false)
    {
        if (IsDisposed) return;
        activityPill.CustomColors = error
            ? () => (UiTheme.Red, UiTheme.Current.RedBack, UiTheme.Red)
            : warning
                ? () => (UiTheme.Amber, UiTheme.Current.AmberBack, UiTheme.Amber)
                : stage == "完了"
                    ? () => (UiTheme.Green, UiTheme.Current.GreenBack, UiTheme.Green)
                    : stage == "待機中"
                        ? () => (UiTheme.Muted, UiTheme.SurfaceAlt, UiTheme.Muted)
                        : () => (UiTheme.AccentText, UiTheme.Selection, UiTheme.AccentText);
        activityPill.StatusText = stage;
        result.Text = message;
        result.ForeColor = error ? UiTheme.Red : warning ? UiTheme.Amber : UiTheme.Muted;
        tips.SetToolTip(result, message);
        errorDetails.Visible = error;
        progress.Active = busy && stage != "プレイ中";
    }

    private LocalGame RequireLocal()
    {
        var game = Selected?.Local ?? throw new UserError("この PC で設定済みのゲームを選んでください。");
        runtime.Service().EnsureIdle(game); return game;
    }

    private string StatusFor(CloudGame cloud, LocalGame? game, bool exeExists, bool isRunning) => game is null ? "この PC で未設定" :
        states.TryGetValue(cloud.GameId, out string? state) ? state : !exeExists ? "実行ファイル不明" :
        isRunning ? "プレイ中" : runtime.Snapshots?.HasPending(cloud.GameId) == true ? "未送信あり" :
        runtime.Errors.ContainsKey(cloud.GameId) ? "エラー" : "準備完了";

    private void RefreshRows()
    {
        if (IsDisposed) return;
        var local = runtime.Repository.Library.Games;
        var totals = PlayTimeLog.Totals((runtime.Catalog?.PlayTimeFiles ?? []).Concat(runtime.PlayTime?.Pending(local.Select(g => g.Definition.GameId)) ?? [])
            .Concat(runtime.PlayTime?.Sent ?? []));
        rows.Clear();
        foreach (var cloud in (runtime.Catalog?.Games ?? []).Concat(local.Select(g => g.Definition)).DistinctBy(g => g.GameId))
        {
            var game = local.SingleOrDefault(g => g.Definition.GameId == cloud.GameId);
            bool exeExists = game is not null && File.Exists(game.ExecutablePath);
            bool isRunning = exeExists && runtime.Process.IsRunning(game!.ExecutablePath);
            totals.TryGetValue(cloud.GameId, out var play);
            rows.Add(new(cloud, game, StatusFor(cloud, game, exeExists, isRunning), play, exeExists, isRunning));
        }

        int attentionCount = rows.Count(r => r.Status is "この PC で未設定" or "実行ファイル不明" or "未送信あり" or "エラー");
        filter.SetBadge(2, attentionCount);
        libraryCountPill.StatusText = rows.Count.ToString();

        FilterRows();

        bool signedIn = runtime.SignedIn, failed = signedIn && runtime.ConnectionFailed, connected = !failed && runtime.AccountName is not null;
        connection.Text = connected ? runtime.AccountName! : failed ? "接続できません" : signedIn ? "接続を確認中…" : "Dropbox に接続";
        connection.ShowChevron = connected || failed;
        accountDot = connected ? () => UiTheme.Green : failed ? () => UiTheme.Red : () => UiTheme.Muted;
        connection.StatusDotColor = accountDot;
        connection.Invalidate();
        tips.SetToolTip(connection, connected ? "Dropbox: " + runtime.AccountName + "（クリックで更新・接続解除）"
            : failed ? "Dropbox に接続できませんでした。クリックして再確認できます。"
            : "Dropbox に接続してセーブを共有します。");
    }

    private void FilterRows()
    {
        if (IsDisposed) return;
        string? selected = preferredSelection ?? Selected?.Cloud.GameId;
        string query = search.Text.Trim();
        IEnumerable<Row> filtered = rows.Where(r =>
        {
            if (states.ContainsKey(r.Cloud.GameId)) return true;
            bool passFilter = filter.SelectedIndex switch
            {
                1 => r.Local is not null,
                2 => r.Status is "この PC で未設定" or "実行ファイル不明" or "未送信あり" or "エラー",
                _ => true
            };
            if (!passFilter) return false;
            if (query.Length == 0) return true;
            return r.Cloud.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                r.Cloud.Engine.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        });

        Row[] visible = (sortMode switch
        {
            SortOrderMode.Name => filtered.OrderBy(r => r.Cloud.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            SortOrderMode.PlayTime => filtered.OrderByDescending(r => r.Play?.Total ?? TimeSpan.Zero).ThenBy(r => r.Cloud.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            _ => filtered.OrderByDescending(r => r.Play?.LastPlayedUtc).ThenBy(r => r.Cloud.DisplayName, StringComparer.CurrentCultureIgnoreCase)
        }).ToArray();

        rebuilding = true;
        hoveredRow = -1;
        hoveredAction = false;
        try
        {
            grid.Rows.Clear();
            foreach (var row in visible)
            {
                int index = grid.Rows.Add(IconFor(row) ?? (object)DBNull.Value, row.Cloud.DisplayName, row.Status, "");
                var item = grid.Rows[index]; item.Tag = row;
                item.Cells["name"].ToolTipText = row.Cloud.DisplayName + "\n" + PlaySummary(row);
                item.Cells["state"].ToolTipText = StatusHint(row);
                item.Cells["action"].ToolTipText = row.Local is null ? "この PC の実行ファイルを選んで設定します。" : "起動前とゲーム終了後に、自動で同期します。";
                if (row.Cloud.GameId == selected) grid.CurrentCell = item.Cells["name"];
            }
        }
        finally { rebuilding = false; }

        bool noGames = rows.Count == 0;
        empty.Visible = visible.Length == 0;
        if (empty.Visible) empty.BringToFront();
        emptyTitle.Text = noGames ? "まだゲームがありません" : "一致するゲームがありません";
        emptyHint.Text = noGames ? "「ゲームを追加」または .exe / .lnk のドロップで登録できます。" : "検索キーワードや絞り込み条件を変えてみてください。";
        emptyAction.Text = noGames ? "ゲームを追加" : "絞り込みをクリア";
        emptyAction.Glyph = noGames ? UiIcon.Plus : UiIcon.Close;
        emptyAction.Variant = noGames ? ButtonVariant.Soft : ButtonVariant.Secondary;
        emptyAction.Invalidate();

        string sortCaption = sortMode switch { SortOrderMode.Name => "名前順", SortOrderMode.PlayTime => "プレイ時間順", _ => "最近プレイした順" };
        countLabel.Text = visible.Length == rows.Count ? $"{rows.Count} ゲーム · {sortCaption}" : $"{visible.Length} / {rows.Count} ゲームを表示中 · {sortCaption}";
        UpdateButtons();
    }

    private (string Text, bool Enabled) RowAction(Row row)
    {
        bool available = initialized && !busy;
        if (row.Local is null) return ("設定する", available);
        if (row.Status is "プレイ中" or "同期中") return (row.Status, false);
        bool idle = row.ExeExists && !row.IsRunning;
        return ("起動", available && idle);
    }

    private static string PlaySummary(Row row)
    {
        string play = row.Play is null ? "プレイ記録なし" : PlayTimeLog.Format(row.Play.Total) + " · " + row.Play.LastPlayedUtc.ToLocalTime().ToString("yyyy/MM/dd");
        return row.Cloud.Engine is "不明" or "" ? play : play + " · " + row.Cloud.Engine;
    }

    private string StatusHint(Row row) => row.Status switch
    {
        "この PC で未設定" => "この PC の実行ファイルを指定すると、クラウドの最新セーブを取り込んで続きから遊べます。",
        "実行ファイル不明" => "登録した実行ファイルが見つかりません。フォルダを移動した場合は「実行ファイルを再指定」で直せます。",
        "未送信あり" => "アップロード待ちのセーブがあります。次の同期時または「更新 (F5)」で再送します。",
        "エラー" => runtime.Errors.GetValueOrDefault(row.Cloud.GameId, "前回の処理を完了できませんでした。"),
        "プレイ中" => busy ? "ゲームの終了を待っています。終了後にセーブを自動でアップロードします。" : "ゲームが起動しています。終了後に同期操作ができます。",
        "同期中" => "セーブの同期を処理しています。完了までお待ちください。",
        _ => runtime.ConnectionFailed ? "Dropbox に接続できません。この PC のセーブで遊べます。" :
            runtime.AccountName is null ? "Dropbox に未接続です。接続すると 2 台目の PC とセーブを同期できます。" : "起動前とゲーム終了後に、自動でセーブを同期します。"
    };

    private static string BannerTone(Row? row) => row?.Status switch
    {
        "未送信あり" => "amber",
        "エラー" or "実行ファイル不明" => "red",
        "プレイ中" or "同期中" => "accent",
        _ => "neutral"
    };

    private void UpdateButtons()
    {
        if (IsDisposed) return;
        var row = Selected;
        bool idle = row?.Local is not null && row.ExeExists && !row.IsRunning;
        bool available = initialized && !busy;

        title.Text = row?.Cloud.DisplayName ?? (rows.Count == 0 ? "Tsuzuri へようこそ" : "ゲームを選んでください");
        engineChip.StatusText = row is null ? "セーブ同期ランチャー" : (row.Cloud.Engine == "不明" ? "保存先を個別設定" : row.Cloud.Engine);
        glyph.GameName = row?.Cloud.DisplayName ?? "T";
        glyph.FullBleedImage = row is null;
        glyph.GameImage = row is null ? UiTheme.AppImage : IconFor(row);
        glyph.Invalidate();

        badge.StatusText = row?.Status ?? "未選択";
        hintBanner.Tone = BannerTone(row);
        hintBanner.Message = row is null
            ? rows.Count == 0 ? "「ゲームを追加」から実行ファイルを選ぶと、セーブの保存先を自動検出します。" : "左の一覧からゲームを選択してください。"
            : StatusHint(row);
        tips.SetToolTip(hintBanner, hintBanner.Message);

        playTimeTile.Value = row?.Play is { } play ? PlayTimeLog.Format(play.Total) : "—";
        lastPlayedTile.Value = row?.Play?.LastPlayedUtc.ToLocalTime().ToString("yyyy/MM/dd") ?? "—";
        lastSyncTile.Value = row?.Local?.LastSyncUtc?.ToLocalTime().ToString("MM/dd HH:mm") ?? "まだ";
        tips.SetToolTip(lastSyncTile, row?.Local?.LastSyncUtc?.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") ?? "まだ同期していません");

        relinkInline.Visible = row?.Status == "実行ファイル不明";
        relinkInline.Enabled = available;

        RebuildDetailPaths(row);

        if (busy && row?.Status == "プレイ中") { launch.Text = "プレイ中…"; launch.Glyph = UiIcon.None; }
        else if (busy && row?.Status == "同期中") { launch.Text = "同期中…"; launch.Glyph = UiIcon.Refresh; }
        else if (row is null) { launch.Text = rows.Count == 0 ? "ゲームを追加" : "ゲームを選んでください"; launch.Glyph = rows.Count == 0 ? UiIcon.Plus : UiIcon.None; }
        else if (row.Local is null) { launch.Text = "この PC で設定"; launch.Glyph = UiIcon.ArrowRight; }
        else { launch.Text = "ゲームを起動"; launch.Glyph = UiIcon.Play; }
        launch.Enabled = available && (row is null ? rows.Count == 0 : row.Local is null || idle);
        launch.Invalidate();

        add.Enabled = connection.Enabled = available;
        refresh.Enabled = available && (runtime.AccountName is not null || runtime.ConnectionFailed);
        emptyAction.Enabled = available;
        grid.Enabled = filter.Enabled = search.Enabled = sortButton.Enabled = !busy;
        grid.InvalidateColumn(grid.Columns["action"]!.Index);

        saveActions.Enabled = more.Enabled = available && row is not null;
        openFolder.Enabled = row?.Local is { } installed && Directory.Exists(Path.GetDirectoryName(installed.ExecutablePath));
        openSaves.Enabled = row?.Local is not null;
        relink.Enabled = available && row?.Local is not null && !row.IsRunning;
        upload.Enabled = download.Enabled = available && idle;
        backups.Enabled = available && row is not null;
        unregister.Enabled = available && row?.Local is not null && !row.IsRunning;

        detailScroll.AutoScrollPosition = Point.Empty;
        detailScroll.Invalidate(true);
    }

    private void RebuildDetailPaths(Row? row)
    {
        savePathStack.SuspendLayout();
        foreach (Control c in savePathStack.Controls.Cast<Control>().ToArray()) { savePathStack.Controls.Remove(c); c.Dispose(); }
        savePathStack.RowStyles.Clear();
        savePathStack.RowCount = 0;

        if (row?.Local is { } local)
        {
            savePathsHeading.Text = local.Locations.Length > 1 ? $"この PC の保存先（{local.Locations.Length} か所）" : "この PC の保存先";
            foreach (var loc in local.Locations)
            {
                var pathRow = new PathRowControl { PathText = LocationText(loc), Clickable = true, Dock = DockStyle.Top, Margin = new(0, 0, 0, 6) };
                var captured = loc;
                pathRow.Click += (_, _) => OpenSaveFolder(captured);
                tips.SetToolTip(pathRow, LocationText(loc) + "\nクリックしてフォルダを開きます");
                int r = savePathStack.RowCount++;
                savePathStack.RowStyles.Add(new(SizeType.AutoSize));
                savePathStack.Controls.Add(pathRow, 0, r);
            }

            exePathHeading.Visible = exePathRow.Visible = true;
            exePathRow.PathText = local.ExecutablePath;
            bool dirExists = Directory.Exists(Path.GetDirectoryName(local.ExecutablePath));
            exePathRow.Clickable = dirExists;
            tips.SetToolTip(exePathRow, local.ExecutablePath + (dirExists ? "\nクリックしてゲームフォルダを開きます" : "\nフォルダが見つかりません"));
        }
        else if (row is not null)
        {
            savePathsHeading.Text = "クラウドの保存先定義";
            foreach (var def in row.Cloud.Locations)
            {
                string desc = def.Base + (string.IsNullOrEmpty(def.RelativePath) ? "" : "/" + def.RelativePath) + (def.Pattern is null ? "" : "/" + def.Pattern);
                var pathRow = new PathRowControl { PathText = desc, Clickable = false, Dock = DockStyle.Top, Margin = new(0, 0, 0, 6) };
                tips.SetToolTip(pathRow, "この PC で設定すると自動で保存先が割り当てられます。");
                int r = savePathStack.RowCount++;
                savePathStack.RowStyles.Add(new(SizeType.AutoSize));
                savePathStack.Controls.Add(pathRow, 0, r);
            }
            exePathHeading.Visible = exePathRow.Visible = false;
        }
        else
        {
            savePathsHeading.Text = "この PC の保存先";
            var placeholder = new PathRowControl { PathText = "ゲームを選ぶと保存先が表示されます。", Clickable = false, Dock = DockStyle.Top };
            savePathStack.RowCount = 1;
            savePathStack.RowStyles.Add(new(SizeType.AutoSize));
            savePathStack.Controls.Add(placeholder, 0, 0);
            exePathHeading.Visible = exePathRow.Visible = false;
        }

        savePathStack.ResumeLayout(true);
    }

    // Opening can fail for reasons outside Tsuzuri, such as no app being associated with .log files.
    private void Open(ProcessStartInfo target)
    {
        try { Process.Start(target)?.Dispose(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        { MessageBox.Show(this, "開けませんでした。\n" + target.FileName + "\n" + error.Message, "開けませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void OpenGameFolder(LocalGame game)
    {
        if (Path.GetDirectoryName(game.ExecutablePath) is { } folder && Directory.Exists(folder))
            Open(new ProcessStartInfo(folder) { UseShellExecute = true });
        else
            MessageBox.Show(this, "ゲームフォルダが見つかりませんでした。\n" + game.ExecutablePath, "ゲームフォルダ");
    }

    // A pattern location shares the game folder, so its first save is selected to show which files are synced.
    private void OpenSaveFolder(SaveLocation location)
    {
        if (!Directory.Exists(location.Path)) { MessageBox.Show(this, "保存先のフォルダはまだ作られていません。\n" + location.Path, "セーブデータのフォルダ"); return; }
        string? save = null;
        if (location.Pattern is not null)
            try { save = SaveFiles.Matching(location.Path, location.Pattern).FirstOrDefault(); }
            catch (Exception error) when (error is UserError or IOException or UnauthorizedAccessException) { }
        Open(save is null ? new ProcessStartInfo(location.Path) { UseShellExecute = true } : new ProcessStartInfo("explorer.exe", "/select,\"" + save + "\""));
    }

    private void OpenActivityLog()
    {
        string logFile = Path.Combine(runtime.Repository.Root, "logs", "vnsave.log");
        string logDir = Path.Combine(runtime.Repository.Root, "logs");
        if (File.Exists(logFile)) Open(new ProcessStartInfo(logFile) { UseShellExecute = true });
        else if (Directory.Exists(logDir)) Open(new ProcessStartInfo(logDir) { UseShellExecute = true });
        else MessageBox.Show(this, "まだログは記録されていません。", "動作ログ");
    }

    private static string LocationText(SaveLocation location) => location.Pattern is null ? location.Path : Path.Combine(location.Path, location.Pattern);

    private Image? IconFor(Row row)
    {
        if (row.Local is not { } game || !row.ExeExists) return null;
        if (!icons.TryGetValue(game.ExecutablePath, out var image))
        {
            try
            {
                string? file = GameDetector.FindIconFile(game.ExecutablePath, game.Definition.DisplayName);
                using var icon = file is not null ? new Icon(file, new Size(64, 64)) : Icon.ExtractAssociatedIcon(game.ExecutablePath);
                image = icon?.ToBitmap();
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException) { image = null; }
            icons[game.ExecutablePath] = image;
        }
        return image;
    }

    private string WindowStatePath => Path.Combine(runtime.Repository.Root, "window.txt");
    // Marks the format below; a file without it held the on-screen size and is ignored.
    private const string WindowStateFormat = "client96";

    // The client size is kept at 96 DPI, like the ClientSize set in the constructor. The form scales its client area
    // to the display after this runs, so a saved on-screen size would grow at every start on a scaled display.
    private void RestoreWindowState()
    {
        try
        {
            if (!File.Exists(WindowStatePath)) return;
            string[] parts = File.ReadAllText(WindowStatePath).Trim().Split(',');
            if (parts.Length < 6 || parts[5] != WindowStateFormat) return;
            int x = int.Parse(parts[0]), y = int.Parse(parts[1]), w = int.Parse(parts[2]), h = int.Parse(parts[3]);
            if (w <= 0 || h <= 0 || !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(x + 40, y + 40, 120, 80)))) return;
            StartPosition = FormStartPosition.Manual;
            Location = new(x, y);
            ClientSize = new(w, h);
            if (parts[4] == "1") WindowState = FormWindowState.Maximized;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or OverflowException) { }
    }

    private void SaveWindowState()
    {
        try
        {
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            // The frame from the window style, since Size - ClientSize is wrong while minimized.
            var frame = SizeFromClientSize(Size.Empty);
            float scale = DeviceDpi / 96f;
            int width = (int)Math.Round((bounds.Width - frame.Width) / scale), height = (int)Math.Round((bounds.Height - frame.Height) / scale);
            Directory.CreateDirectory(runtime.Repository.Root);
            File.WriteAllText(WindowStatePath, $"{bounds.X},{bounds.Y},{width},{height},{(WindowState == FormWindowState.Maximized ? "1" : "0")},{WindowStateFormat}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closing.Cancel(); tips.Dispose(); saveMenu.Dispose(); moreMenu.Dispose(); accountMenu.Dispose(); sortMenu.Dispose(); rowMenu.Dispose();
            foreach (var image in icons.Values) image?.Dispose();
        }
        base.Dispose(disposing);
    }
}
