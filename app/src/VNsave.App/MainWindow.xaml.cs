using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace VNsave.App;

// The window: what it shows. What it does is in MainWindow.Actions.cs.
public sealed partial class MainWindow : Window
{
    private enum SortBy { Recent, Title, Time }
    private enum Dot { Good, Busy, Warn, Bad, Off }
    // The one thing going on. Id is the game it is about, if any.
    private sealed record Work(string? Id, string Label, string Text);

    private readonly AppRuntime runtime;
    private readonly Library library;
    private readonly Overlays overlays;
    private readonly CancellationTokenSource closing = new();
    private readonly ConcurrentDictionary<string, GameIcon?> icons = new(StringComparer.OrdinalIgnoreCase);
    // The newest line last shown for each game, so a line that is new can come in from above.
    private readonly Dictionary<string, DateTimeOffset> newest = [];
    private IReadOnlyList<GameEntry> entries = [];
    private RowView[] rows = [];
    private string? selectedId;
    private SortBy sort;
    private Dot status;
    private Work? work;
    private bool rebuilding, closed, endingSession, closeAnyway;
    private (Task Task, CancellationTokenSource Stop)? scan;
    private DateTime drawn;

    internal GameEntry? Selected => entries.FirstOrDefault(e => e.Id == selectedId);
    internal IReadOnlyList<GameEntry> Entries => entries;
    internal Overlays Asked => overlays;
    internal bool Busy => work is not null;
    private bool Ready => runtime.Ready && work is null;
    private static bool Motion => SystemParameters.ClientAreaAnimation;

    public MainWindow(AppRuntime runtime)
    {
        this.runtime = runtime;
        library = new(runtime);
        Theme.Current.Apply(Application.Current.Resources);
        SetAccent(null);
        InitializeComponent();
        overlays = new(Questions);
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Tsuzuri;component/Tsuzuri.ico"));
        WindowFrame.Restore(this, runtime.Repository.Root);
        ConnectEvents();
        library.LoadCache();
        Draw();
    }

    private void ConnectEvents()
    {
        SourceInitialized += (_, _) => WindowFrame.Paint(this, Theme.Current);
        Loaded += async (_, _) => await StartAsync();
        Closing += OnClosing;
        Closed += (_, _) => { closed = true; closing.Cancel(); };
        if (Application.Current is { } app) app.SessionEnding += (_, _) => endingSession = true;
        // A game may have been played, moved or started elsewhere while this window was in the background.
        Activated += (_, _) => { if (Ready && !overlays.Any && DateTime.UtcNow - drawn > TimeSpan.FromSeconds(2)) { Draw(); Scan(); } };
        SizeChanged += (_, _) => { if (Selected is { } entry) DrawRecord(entry); };
        PreviewKeyDown += OnKey;

        Games.SelectionChanged += (_, _) =>
        {
            if (rebuilding || Games.SelectedItem is not RowView row || row.Entry.Id == selectedId) return;
            selectedId = row.Entry.Id;
            DrawGame(turn: true);
            Scan();
        };
        Games.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter && !overlays.Any) { e.Handled = true; await PrimaryAsync(); } };
        Games.MouseDoubleClick += async (_, e) => { if (e.ChangedButton == MouseButton.Left && RowAt(e.OriginalSource) is not null && !IsButton(e.OriginalSource)) await PrimaryAsync(); };
        Games.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(async (_, e) =>
        {
            if (RowAt(e.OriginalSource) is not { } row) return;
            Select(row.Entry.Id);
            await PrimaryAsync();
        }));
        Games.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (RowAt(e.OriginalSource) is not { } row || Selected is null) return;
            e.Handled = true;
            Select(row.Entry.Id);
            OpenMenu(Games, GameMenu(Selected), atPointer: true);
        };

        AddButton.Click += async (_, _) => await AddGameAsync();
        WelcomeButton.Click += async (_, _) => { if (runtime.SignedIn) await AddGameAsync(); else await ConnectAsync(); };
        MainButton.Click += async (_, _) => await PrimaryAsync();
        SaveButton.Click += (_, _) => { if (Selected is { } entry) OpenMenu(SaveButton, SaveMenu(entry)); };
        OtherButton.Click += (_, _) => { if (Selected is { } entry) OpenMenu(OtherButton, OtherMenu(entry)); };
        SortButton.Click += (_, _) => OpenMenu(SortButton, [.. new[] { (SortBy.Recent, "最近遊んだ順"), (SortBy.Title, "題名順"), (SortBy.Time, "長く遊んだ順") }
            .Select(s => Item(s.Item2, () => { sort = s.Item1; Draw(); Games.ScrollIntoView(Games.SelectedItem); }, gesture: sort == s.Item1 ? "✓" : ""))]);
        AccountButton.Click += async (_, _) =>
        {
            if (library.Link == Link.None) await ConnectAsync();
            else OpenMenu(AccountButton, [Item("接続と一覧を更新", () => _ = RefreshAsync(), Ready, "F5"), null, Item("Dropbox の接続を解除…", () => _ = DisconnectAsync(), Ready, danger: true)]);
        };
        ThemeButton.Click += (_, _) =>
        {
            Theme.Toggle(runtime.Repository.Root);
            Theme.Current.Apply(Application.Current.Resources);
            WindowFrame.Paint(this, Theme.Current);
            Draw();
        };
        LogButton.Click += (_, _) => OpenLog();
        GamePath.Click += (_, _) => { if (Selected?.Local is { } game) OpenGameFolder(game); };

        Search.GotKeyboardFocus += (_, _) => WidenSearch();
        Search.LostKeyboardFocus += (_, _) => WidenSearch();
        Find.MouseLeftButtonDown += (_, e) => { Search.Focus(); e.Handled = true; };
        Search.TextChanged += (_, _) => { WidenSearch(); ShowMatches(); if (Search.Text.Trim().Length > 0 && rows.FirstOrDefault(Matches) is { } hit) Select(hit.Entry.Id); };
        Search.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Search.Clear(); FocusList(); }
            else if (e.Key == Key.Enter && Search.Text.Trim().Length > 0 && Games.SelectedItem is RowView row && Matches(row)) { e.Handled = true; FocusList(); await PrimaryAsync(); }
        };

        DragOver += (_, e) =>
        {
            bool wanted = Ready && !overlays.Any && DroppedGame(e.Data) is not null;
            e.Effects = wanted ? DragDropEffects.Copy : DragDropEffects.None;
            AddButton.Tag = wanted ? "drop" : null;
            e.Handled = true;
        };
        DragLeave += (_, _) => AddButton.Tag = null;
        Drop += async (_, e) =>
        {
            AddButton.Tag = null;
            if (Ready && !overlays.Any && DroppedGame(e.Data) is { } path) { Activate(); await AddGameAsync(path); }
        };
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (overlays.Any) return;
        var (key, control) = (e.Key, Keyboard.Modifiers == ModifierKeys.Control);
        if (key == Key.F5) { e.Handled = true; _ = RefreshAsync(); }
        else if (key == Key.N && control) { e.Handled = true; _ = AddGameAsync(); }
        else if (key == Key.F && control && Find.IsVisible && Games.IsEnabled) { e.Handled = true; Search.Focus(); Search.SelectAll(); }
    }

    private static string? DroppedGame(IDataObject data) => data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && File.Exists(files[0]) &&
        Path.GetExtension(files[0]).ToLowerInvariant() is ".exe" or ".lnk" ? ((string[])data.GetData(DataFormats.FileDrop))[0] : null;

    private static RowView? RowAt(object source)
    {
        for (var item = source as DependencyObject; item is not null; item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
            if (item is ListBoxItem { DataContext: RowView row }) return row;
        return null;
    }
    private static bool IsButton(object source)
    {
        for (var item = source as DependencyObject; item is Visual; item = VisualTreeHelper.GetParent(item)) if (item is Button) return true;
        return false;
    }

    // ---- drawing ----

    // Reads everything again and shows it. Cheap enough to call after every step.
    internal void Draw()
    {
        if (closed) return;
        drawn = DateTime.UtcNow;
        entries = library.Read();
        LoadIcons();
        bool focused = Games.IsKeyboardFocusWithin;
        var ordered = sort switch
        {
            SortBy.Title => entries.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase),
            SortBy.Time => entries.OrderByDescending(e => e.Play?.Total ?? TimeSpan.Zero).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => entries.OrderByDescending(e => e.Play?.LastPlayedUtc ?? e.Local?.LastSyncUtc).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
        };
        rows = ordered.Select(e => new RowView(e, IconOf(e), Ready && e.CanStart)).ToArray();
        if (rows.All(r => r.Entry.Id != selectedId)) selectedId = rows.FirstOrDefault()?.Entry.Id;
        rebuilding = true;
        Games.ItemsSource = rows;
        Games.SelectedItem = rows.FirstOrDefault(r => r.Entry.Id == selectedId);
        rebuilding = false;
        Games.IsEnabled = work is null;
        if (focused && work is null) FocusList();
        ShowMatches();

        bool any = rows.Length > 0;
        ListTools.Visibility = any ? Visibility.Visible : Visibility.Hidden;
        SortText.Text = sort switch { SortBy.Title => "題名順", SortBy.Time => "長く遊んだ順", _ => "最近遊んだ順" };
        Search.IsEnabled = work is null;
        AddButton.IsEnabled = WelcomeButton.IsEnabled = Ready;
        ThemeIcon.Data = (Geometry)FindResource(Theme.Current.IsDark ? "SunIcon" : "MoonIcon");
        ThemeButton.ToolTip = Theme.Current.IsDark ? "明るい画面にする" : "暗い画面にする";
        System.Windows.Automation.AutomationProperties.SetName(ThemeButton, (string)ThemeButton.ToolTip);
        DrawAccount();
        DrawStatus();
        DrawGame(turn: false);
    }

    private void DrawAccount()
    {
        var link = library.Link;
        AccountText.Text = link switch { Link.None => "Dropbox につなぐ", Link.Checking => "Dropbox を確認しています", Link.Failed => "Dropbox につながりません", _ => "Dropbox" };
        AccountDot.SetResourceReference(Shape.FillProperty, link switch { Link.Connected => "Ok", Link.Failed => "Bad", _ => "Faint" });
        AccountChevron.Visibility = link is Link.Connected or Link.Failed ? Visibility.Visible : Visibility.Collapsed;
        AccountButton.IsEnabled = Ready;
        AccountButton.ToolTip = link == Link.Connected ? runtime.AccountName + " の Dropbox につながっています。" : null;
    }

    private void DrawStatus()
    {
        StatusDot.SetResourceReference(Shape.FillProperty, status switch { Dot.Good => "Ok", Dot.Busy => "On", Dot.Warn => "Warn", Dot.Bad => "Bad", _ => "Faint" });
        StatusText.ToolTip = StatusText.Text;
    }

    private void Say(Dot dot, string text) { status = dot; StatusText.Text = text; DrawStatus(); }

    private GameIcon? IconOf(GameEntry entry) => entry.Local is { } game ? icons.GetValueOrDefault(game.ExecutablePath) : null;

    private void LoadIcons()
    {
        var missing = entries.Select(e => e.Local).OfType<LocalGame>().Where(g => !icons.ContainsKey(g.ExecutablePath)).ToArray();
        if (missing.Length == 0) return;
        foreach (var game in missing) icons[game.ExecutablePath] = null;
        _ = Task.Run(() =>
        {
            bool found = false;
            foreach (var game in missing)
                if (File.Exists(game.ExecutablePath) && GameIcon.Load(game) is { } icon) { icons[game.ExecutablePath] = icon; found = true; }
            if (found) Dispatcher.BeginInvoke(Draw);
        });
    }

    private static void SetAccent(Accent? accent)
    {
        accent ??= IconColor.For(null, Theme.Current.IsDark, Theme.Current.Ink, Theme.Current.Page);
        var resources = Application.Current.Resources;
        (resources["On"], resources["Btn"], resources["BtnText"]) = (Theme.Brush(accent.Text), Theme.Brush(accent.Button), Theme.Brush(accent.ButtonText));
    }

    private void DrawGame(bool turn)
    {
        var entry = Selected;
        Detail.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        Welcome.Visibility = entry is null && runtime.Ready ? Visibility.Visible : Visibility.Collapsed;
        var icon = entry is null ? null : IconOf(entry);
        SetAccent(entry is null ? null : IconColor.For(icon?.Color, Theme.Current.IsDark, Theme.Current.Ink, Theme.Current.Page));
        if (entry is null)
        {
            bool signedIn = runtime.SignedIn;
            WelcomeTitle.Text = signedIn ? "まだゲームがありません" : "Dropbox につないで始めます";
            WelcomeText.Text = signedIn ? "ゲームの .exe かショートカットをここに落とすと、\nセーブの場所を探して登録します。"
                : "セーブは、Dropbox の中の Tsuzuri 用フォルダだけに置きます。\nほかのファイルには触れません。";
            WelcomeButton.Content = signedIn ? "ゲームを追加" : "Dropbox につなぐ";
            return;
        }

        bool mine = work?.Id == entry.Id;
        ArtInitial.Text = icon is null ? System.Globalization.StringInfo.GetNextTextElement(entry.Title) : "";
        bool small = icon is { Size: < 96 };
        ArtFull.Source = small ? null : icon?.Image;
        ArtBack.Source = small ? icon!.Image : null;
        ArtSmall.Background = small ? RowView.Cover(icon) : null;
        ArtSmall.Width = ArtSmall.Height = small ? Math.Min(icon!.Size, 64) : 0;
        TitleText.Text = entry.Title;
        TitleText.FontSize = entry.Title.Length > 22 ? 22 : 27;
        TitleText.ToolTip = entry.Cloud.Engine is "不明" or "" ? entry.Title : entry.Title + "\n" + entry.Cloud.Engine;
        SentenceText.Text = mine ? work!.Text : entry.Sentence;
        SentenceText.ToolTip = entry.State == GameState.Failed ? runtime.Errors.GetValueOrDefault(entry.Id) : null;
        SentenceText.SetResourceReference(TextBlock.ForegroundProperty, !mine && entry.State == GameState.Failed ? "Bad" : "Ink");
        PlayedText.Text = entry.Play is { } play ? $"これまでに {PlayTimeLog.Format(play.Total)}　最後は {Words.Day(play.LastPlayedUtc)}に {PlayTimeLog.Format(entry.LastSession!.Value)}"
            : library.Link is Link.Connected ? "まだ遊んでいません" : "遊んだ記録は、Dropbox につながると表示します";

        var (label, play2, enabled) = mine ? (work!.Label, false, false) : entry.State switch
        {
            GameState.Unset => ("この PC で設定する", false, true), GameState.Missing => ("ゲームの場所を選び直す", false, true), GameState.Running => ("起動中", false, false),
            _ => (entry.HasSave ? "続きから" : "はじめから", true, true)
        };
        MainText.Text = label;
        MainIcon.Visibility = play2 ? Visibility.Visible : Visibility.Collapsed;
        MainButton.IsEnabled = enabled && Ready;
        SaveButton.IsEnabled = OtherButton.IsEnabled = Ready;

        Paths.Visibility = entry.Local is null ? Visibility.Collapsed : Visibility.Visible;
        SavePaths.Children.Clear();
        foreach (var location in entry.Local?.Locations ?? [])
        {
            var link = new Button { Content = LocationText(location), ToolTip = LocationText(location) + "\nフォルダを開く", Style = (Style)FindResource("PathLink") };
            link.Click += (_, _) => OpenSaveFolder(location);
            SavePaths.Children.Add(link);
        }
        GamePath.Content = entry.Local?.ExecutablePath;
        GamePath.ToolTip = entry.Local?.ExecutablePath + "\nフォルダを開く";

        DrawRecord(entry);
        if (!turn) return;
        RecordScroll.ScrollToTop();
        if (!Motion) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Detail.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        Detail.RenderTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    private void DrawRecord(GameEntry entry)
    {
        var shown = entry.Record.Take(SaveRecord.MaxRows).ToArray();
        bool added = shown.Length > 0 && newest.TryGetValue(entry.Id, out var before) && shown[0].At > before;
        if (shown.Length > 0) newest[entry.Id] = shown[0].At;
        Lanes.Show(shown);
        Record.ItemsSource = LineView.From(shown, DateTimeOffset.Now, added && Motion, ActualWidth > 0 ? ActualWidth : Width);
        LaneNames.Children.Clear();
        void Name(string text, double x)
        {
            var name = new TextBlock { Text = text, FontSize = 11.5, Width = 66, TextAlignment = TextAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Canvas.SetLeft(name, x - 33);
            LaneNames.Children.Add(name);
        }
        if (shown.Any(r => r.Place == Place.ThisPc)) Name("この PC", LaneGraph.ThisPcX);
        if (shown.Any(r => r.Place == Place.OtherPc)) Name("もう 1 台", LaneGraph.OtherPcX);
        int left = entry.Record.Count - shown.Length;
        RecordNote.Text = shown.Length == 0 ? entry.HasSave && library.Link != Link.Connected ? "セーブの記録は、Dropbox につながると表示します。" : "遊び終わるたびに、ここにセーブが 1 行ずつ増えます。"
            : left > 0 ? $"これより前の {left} 件は省いています。" : "";
    }

    private void Select(string id)
    {
        if (rows.FirstOrDefault(r => r.Entry.Id == id) is not { } row) return;
        Games.SelectedItem = row;
        Games.ScrollIntoView(row);
    }

    private void FocusList()
    {
        Games.UpdateLayout();
        if (Games.ItemContainerGenerator.ContainerFromItem(Games.SelectedItem) is ListBoxItem item) item.Focus(); else Games.Focus();
    }

    private bool Matches(RowView row)
    {
        string query = Search.Text.Trim();
        return row.Entry.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) || row.Entry.Cloud.Engine.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    // What does not match stays in its place, faint.
    private void ShowMatches() { foreach (var row in rows) row.Opacity = (work is null ? Matches(row) : work.Id is null || row.Entry.Id == work.Id) ? 1 : .3; }

    private void WidenSearch()
    {
        bool open = Search.IsKeyboardFocused || Search.Text.Length > 0;
        Find.SetResourceReference(Border.BackgroundProperty, open ? "WallHover" : "Wall");
        Find.SetResourceReference(Border.BorderBrushProperty, open ? "Line" : "Wall");
        double width = open ? 176 : 32;
        if (Motion) Find.BeginAnimation(WidthProperty, new DoubleAnimation(width, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else { Find.BeginAnimation(WidthProperty, null); Find.Width = width; }
    }

    private void ShowProgress(bool on)
    {
        if (on == (Progress.Visibility == Visibility.Visible)) return;
        Progress.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ProgressPlace.BeginAnimation(TranslateTransform.XProperty, on && Motion ? new DoubleAnimation(-420, Math.Max(ActualWidth, 1180), TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        ProgressPlace.X = on ? 0 : -420;
    }

    // ---- menus ----

    private static MenuItem Item(string text, Action action, bool enabled = true, string gesture = "", bool danger = false)
    {
        var item = new MenuItem { Header = text, IsEnabled = enabled, InputGestureText = gesture };
        if (danger && enabled) item.SetResourceReference(ForegroundProperty, "Bad");
        item.Click += (_, _) => action();
        return item;
    }

    // The menu opened last.
    internal ContextMenu? Menu { get; private set; }

    private void OpenMenu(UIElement at, IEnumerable<MenuItem?> items, bool atPointer = false)
    {
        var menu = new ContextMenu { PlacementTarget = at, Placement = atPointer ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom, HorizontalOffset = atPointer ? 0 : -4, VerticalOffset = 4 };
        foreach (var item in items) menu.Items.Add(item as object ?? new Separator());
        Menu = menu;
        menu.IsOpen = true;
    }

    private MenuItem?[] SaveMenu(GameEntry entry) =>
    [
        Item("この PC のセーブを送る", () => _ = UploadAsync(entry), Ready && entry.CanStart),
        Item("クラウドの最新を取り込む…", () => _ = DownloadAsync(entry), Ready && entry.CanStart),
        null,
        Item("Dropbox のバックアップを開く…", () => _ = OpenBackupsAsync(entry), Ready)
    ];

    private MenuItem?[] OtherMenu(GameEntry entry)
    {
        if (entry.Local is not { } game) return [Item("登録情報を見る", () => _ = ShowInfoAsync(entry))];
        bool idle = Ready && entry.State != GameState.Running;
        return
        [
            Item("ゲームのフォルダを開く", () => OpenGameFolder(game)),
            .. game.Locations.Select(l => Item("セーブのフォルダを開く", () => OpenSaveFolder(l), gesture: game.Locations.Length > 1 ? Path.GetFileName(l.Path.TrimEnd('\\')) : "")),
            null,
            Item("ゲームの場所を変える…", () => _ = RelinkAsync(entry), idle),
            Item("登録情報を見る", () => _ = ShowInfoAsync(entry)),
            null,
            Item("この PC の登録を外す…", () => _ = UnregisterAsync(entry), idle, danger: true)
        ];
    }

    private MenuItem?[] GameMenu(GameEntry entry) =>
    [
        Item(entry.State switch { GameState.Unset => "この PC で設定する…", GameState.Missing => "ゲームの場所を選び直す…", _ => entry.HasSave ? "続きから" : "はじめから" },
            () => _ = PrimaryAsync(), Ready && entry.State != GameState.Running, "Enter"),
        null, .. SaveMenu(entry), null, .. OtherMenu(entry)
    ];

    // ---- folders ----

    // Replaced in the tests, where nothing may open on the desktop.
    internal Action<ProcessStartInfo> Start { get; set; } = target => Process.Start(target)?.Dispose();

    private void Open(ProcessStartInfo target)
    {
        try { Start(target); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        { _ = overlays.AskAsync("開けませんでした", target.FileName + "\n" + error.Message, 0, new Choice("戻る")); }
    }
    private void OpenFolder(string path) => Open(new ProcessStartInfo(path) { UseShellExecute = true });

    private void OpenGameFolder(LocalGame game)
    {
        if (Path.GetDirectoryName(game.ExecutablePath) is { } folder && Directory.Exists(folder)) OpenFolder(folder);
        else Say(Dot.Bad, "ゲームのフォルダが見つかりませんでした。" + game.ExecutablePath);
    }

    // A pattern location shares the game folder, so its first save is selected to show which files are synced.
    private void OpenSaveFolder(SaveLocation location)
    {
        if (!Directory.Exists(location.Path)) { Say(Dot.Warn, "セーブのフォルダは、まだ作られていません。" + location.Path); return; }
        string? save = null;
        if (location.Pattern is not null)
            try { save = SaveFiles.Matching(location.Path, location.Pattern).FirstOrDefault(); }
            catch (Exception error) when (error is UserError or IOException or UnauthorizedAccessException) { }
        if (save is null) OpenFolder(location.Path); else Open(new ProcessStartInfo("explorer.exe", "/select,\"" + save + "\""));
    }

    private void OpenLog()
    {
        string folder = Path.Combine(runtime.Repository.Root, "logs"), file = Path.Combine(folder, "vnsave.log");
        if (File.Exists(file)) OpenFolder(file); else Say(Dot.Off, "ログはまだありません。");
    }

    private static string LocationText(SaveLocation location) => location.Pattern is null ? location.Path : Path.Combine(location.Path, location.Pattern);
}
