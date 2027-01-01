using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VNsave.App;

// The title and the save folders of a new game. The answer is null when the user stopped.
public sealed partial class Registration : Border
{
    public sealed record Result(string Title, SaveCandidate[] Locations);

    private readonly Overlays overlays;
    private readonly Func<string, string?> pickFolder;
    private bool inspecting;

    public static Task<Result?> AskAsync(Overlays overlays, DetectionResult detection, GameIcon? icon, Func<string, string?> pickFolder) =>
        overlays.ShowAsync<Result?>(close => new Registration(overlays, detection, icon, pickFolder, close), null);

    private Registration(Overlays overlays, DetectionResult detection, GameIcon? icon, Func<string, string?> pickFolder, Action<Result?> close)
    {
        (this.overlays, this.pickFolder) = (overlays, pickFolder);
        InitializeComponent();
        var accent = IconColor.For(icon?.Color, Theme.Current.IsDark, Theme.Current.Ink, Theme.Current.Page);
        (Resources["On"], Resources["Btn"], Resources["BtnText"]) = (Theme.Brush(accent.Text), Theme.Brush(accent.Button), Theme.Brush(accent.ButtonText));
        Place.Text = detection.Identity.ExecutablePath + (detection.Engine is "不明" or "" ? "" : "　" + detection.Engine);
        Place.ToolTip = detection.Identity.ExecutablePath;
        if (RowView.Cover(icon) is { } cover) { Picture.Background = cover; Picture.Visibility = Visibility.Visible; }
        NameBox.Text = detection.Identity.DisplayName;
        foreach (var candidate in detection.Candidates.OrderByDescending(c => c.HasFiles).ThenByDescending(c => c.LastWriteUtc)) Add(candidate, detection.IsPreselected(candidate));
        NameBox.TextChanged += (_, _) => Update();
        NameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter && Register.IsEnabled) { e.Handled = true; close(Answer()); } };
        Register.Click += (_, _) => close(Answer());
        Quit.Click += (_, _) => close(null);
        Other.Click += async (_, _) => await AddFolderAsync();
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
        Update();
    }

    private IEnumerable<CheckBox> Boxes => Candidates.Children.Cast<CheckBox>();
    private SaveCandidate[] Chosen => Boxes.Where(b => b.IsChecked == true).Select(b => (SaveCandidate)b.Tag).ToArray();
    private Result Answer() => new(NameBox.Text.Trim(), Chosen);

    private void Add(SaveCandidate candidate, bool chosen)
    {
        var about = new DockPanel();
        var facts = new StackPanel { Margin = new(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(facts, Dock.Right);
        facts.Children.Add(Small(!candidate.Exists ? "まだありません" : !candidate.HasFiles ? "空のフォルダ" : $"{candidate.FileCount:N0}{(candidate.CountCapped ? "+" : "")} ファイル", "Ink", TextAlignment.Right));
        if (candidate.LastWriteUtc is { } written) facts.Children.Add(Small(Words.Day(written), "Muted", TextAlignment.Right));
        about.Children.Add(facts);
        about.Children.Add(new StackPanel
        {
            Children = { new TextBlock { Text = candidate.DisplayPath, TextTrimming = TextTrimming.CharacterEllipsis }, Small(candidate.Reason, "Muted", TextAlignment.Left) }
        });
        var box = new CheckBox { Content = about, Tag = candidate, IsChecked = chosen, ToolTip = candidate.DisplayPath + "\n" + candidate.Reason };
        box.SetResourceReference(StyleProperty, "Candidate");
        System.Windows.Automation.AutomationProperties.SetName(box, candidate.DisplayPath);
        box.Checked += (_, _) => Update();
        box.Unchecked += (_, _) => Update();
        Candidates.Children.Add(box);
    }

    private static TextBlock Small(string text, string color, TextAlignment align)
    {
        var block = new TextBlock { Text = text, FontSize = 12, Margin = new(0, 4, 0, 0), TextAlignment = align, TextTrimming = TextTrimming.CharacterEllipsis };
        if (align == TextAlignment.Right && color == "Ink") block.Margin = new(0);
        block.SetResourceReference(TextBlock.ForegroundProperty, color);
        return block;
    }

    private void Update()
    {
        var chosen = Chosen;
        None.Visibility = Candidates.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = inspecting ? "フォルダの中を確認しています。" : chosen.Length == 0 ? "同期するセーブの場所を選んでください。"
            : chosen.Any(c => c.Pattern is not null) ? $"{chosen.Length} か所を、遊ぶたびに同期します。ゲームのフォルダの中は、名前が合うセーブだけが対象です。"
            : $"{chosen.Length} か所を、遊ぶたびに同期します。フォルダの中身すべてが対象です。";
        Register.IsEnabled = !inspecting && chosen.Length > 0 && NameBox.Text.Trim().Length > 0;
        Other.IsEnabled = !inspecting;
    }

    private async Task AddFolderAsync()
    {
        if (pickFolder("セーブのフォルダを選んでください") is not { } path) return;
        inspecting = true; Update();
        try
        {
            string? pattern = null;
            if (await Task.Run(() => HoldsTheGame(path)))
            {
                // The game's own folder: taking all of it would put the game itself into Dropbox.
                pattern = await AskPatternAsync(path);
                if (pattern is null) return;
            }
            var known = Boxes.FirstOrDefault(b => b.Tag is SaveCandidate c && c.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && string.Equals(c.Pattern, pattern, StringComparison.OrdinalIgnoreCase));
            if (known is not null) known.IsChecked = true;
            else Add(await Task.Run(() => SaveCandidate.Inspect(path, pattern is null ? "選んだフォルダ" : "選んだフォルダの中の、名前が合うファイル", pattern)), true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or UserError)
        { await overlays.AskAsync("そのフォルダを読めませんでした", error.Message, 0, new Choice("戻る")); }
        finally { inspecting = false; Update(); }
    }

    private static bool HoldsTheGame(string path)
    {
        try
        {
            return Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Take(2000).Any(f => SaveFiles.GameArchives.Contains(Path.GetExtension(f)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string SuggestPattern(string path)
    {
        try
        {
            string[] names = Directory.EnumerateFiles(path).Select(f => Path.GetFileName(f)).ToArray();
            foreach (var (extension, pattern) in new[] { (".sav", "*.sav"), (".rvdata2", "Save*.rvdata2"), (".rvdata", "Save*.rvdata"), (".rxdata", "Save*.rxdata"), (".lsd", "Save*.lsd") })
                if (names.Any(n => n.EndsWith(extension, StringComparison.OrdinalIgnoreCase))) return pattern;
            if (names.Any(n => n.StartsWith("save", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))) return "save*.dat";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return "*.sav";
    }

    private Task<string?> AskPatternAsync(string path) => overlays.ShowAsync<string?>(close =>
    {
        var title = new TextBlock { Text = "セーブのファイル名を教えてください", FontSize = 21, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "Heading");
        var text = new TextBlock { Text = "このフォルダにはゲーム本体も入っています。フォルダ直下の、名前が合うファイルだけを同期します。複数あるときは ; で区切ります（例: *.sav;save*.dat）。", TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new(0, 10, 0, 14) };
        var input = new TextBox { Text = SuggestPattern(path) };
        input.SetResourceReference(StyleProperty, "Field");
        System.Windows.Automation.AutomationProperties.SetName(input, "セーブのファイル名");
        var result = new TextBlock { FontSize = 12, Margin = new(0, 9, 0, 18), TextWrapping = TextWrapping.Wrap };
        var accept = new Button { Content = "この名前で追加する", Height = 44, MinWidth = 190, FontSize = 15, Margin = new(8, 0, 0, 0) };
        accept.SetResourceReference(StyleProperty, "Main");
        var back = new Button { Content = "やめる", Height = 44 };
        back.SetResourceReference(StyleProperty, "More");
        void Check()
        {
            try
            {
                string pattern = input.Text.Trim();
                SaveFiles.ValidatePattern(pattern);
                int count = SaveFiles.Matching(path, pattern).Count();
                result.Text = count > 0 ? $"いま {count} 個のファイルが合っています。" : "いま合うファイルはありません。初めてセーブする前でも登録できます。";
                result.SetResourceReference(TextBlock.ForegroundProperty, count > 0 ? "Ok" : "Muted");
                accept.IsEnabled = true;
            }
            catch (Exception error) when (error is UserError or IOException or UnauthorizedAccessException)
            {
                result.Text = error is UserError ? error.Message : "フォルダを読めませんでした。";
                result.SetResourceReference(TextBlock.ForegroundProperty, "Bad");
                accept.IsEnabled = false;
            }
        }
        input.TextChanged += (_, _) => Check();
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter && accept.IsEnabled) { e.Handled = true; close(input.Text.Trim()); } };
        accept.Click += (_, _) => close(input.Text.Trim());
        back.Click += (_, _) => close(null);
        Check();
        var panel = new Border
        {
            Width = 560, CornerRadius = new(8), Padding = new(30, 24, 30, 22),
            Child = new StackPanel { Children = { title, text, input, result, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { back, accept } } } }
        };
        panel.SetResourceReference(BackgroundProperty, "Page");
        foreach (string key in new[] { "On", "Btn", "BtnText" }) panel.Resources[key] = Resources[key];
        panel.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return panel;
    }, null);
}
