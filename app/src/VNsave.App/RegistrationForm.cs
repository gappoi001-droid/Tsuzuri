using System.Diagnostics;
using System.Drawing.Drawing2D;
using VNsave.Core;

namespace VNsave.App;

public sealed class RegistrationForm : Form
{
    private readonly StyledTextBox name = new() { Dock = DockStyle.Fill, AccessibleName = "ゲームの表示名", PlaceholderText = "ゲームのタイトルを入力" };
    private readonly LibraryGrid folders = new() { AccessibleName = "バックアップする保存先" };
    private readonly Label selection = UiTheme.Label("", 9f, UiTheme.Muted);
    private readonly RoundedButton register = UiTheme.Button("登録する", ButtonVariant.Primary);
    private readonly Label empty = UiTheme.Label("保存先が見つかりませんでした。\n「フォルダを追加」で保存先を指定してください。", 10.5f, UiTheme.Muted);
    private readonly ToolTip tips = new() { AutoPopDelay = 20000, InitialDelay = 350 };
    private bool inspecting;
    private int hoveredRow = -1;

    public string DisplayName => name.Text.Trim();
    public SaveCandidate[] SelectedLocations => folders.Rows.Cast<DataGridViewRow>().Where(r => r.Cells[0].Value is true).Select(r => (SaveCandidate)r.Tag!).ToArray();

    public RegistrationForm(DetectionResult detection)
    {
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Text = "ゲームを登録 · Tsuzuri"; Icon = UiTheme.AppIcon; ClientSize = new(920, 650); MinimumSize = new(800, 540);
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; MaximizeBox = false;
        Font = UiTheme.Font(); BackColor = UiTheme.Background; ForeColor = UiTheme.Ink; UiTheme.Window(this);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(28, 22, 28, 20), ColumnCount = 1, RowCount = 8, BackColor = UiTheme.Background };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 36));  // Heading
        layout.RowStyles.Add(new(SizeType.Absolute, 48));  // Executable path pill
        layout.RowStyles.Add(new(SizeType.Absolute, 24));  // Name label
        layout.RowStyles.Add(new(SizeType.Absolute, 50));  // Name input
        layout.RowStyles.Add(new(SizeType.Absolute, 34));  // Candidates header + engine chip
        layout.RowStyles.Add(new(SizeType.Percent, 100));  // Candidates card
        layout.RowStyles.Add(new(SizeType.Absolute, 36));  // Selection summary
        layout.RowStyles.Add(new(SizeType.Absolute, 42));  // Bottom actions

        layout.Controls.Add(UiTheme.Label("ゲームと保存先を確認", 17.5f, bold: true), 0, 0);

        var exeRow = new PathRowControl
        {
            PathText = detection.Identity.ExecutablePath,
            Clickable = Directory.Exists(Path.GetDirectoryName(detection.Identity.ExecutablePath)),
            Dock = DockStyle.Top,
            Margin = new(0, 4, 0, 8)
        };
        exeRow.Click += (_, _) =>
        {
            if (Path.GetDirectoryName(detection.Identity.ExecutablePath) is { } folder && Directory.Exists(folder))
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        };
        tips.SetToolTip(exeRow, detection.Identity.ExecutablePath + "\nクリックしてフォルダを開きます");
        layout.Controls.Add(exeRow, 0, 1);

        layout.Controls.Add(UiTheme.Label("ゲームの表示名", 9.5f, bold: true), 0, 2);
        name.Text = detection.Identity.DisplayName;
        name.Height = 38;
        name.Margin = new(0, 2, 0, 10);
        layout.Controls.Add(name, 0, 3);

        var sectionBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new(0), Padding = new(0, 4, 0, 0), BackColor = Color.Transparent };
        var sectionTitle = UiTheme.Label("バックアップする保存先", 9.5f, bold: true);
        sectionTitle.Margin = new(0, 2, 10, 0);
        var enginePill = new StatusPill
        {
            StatusText = "検出: " + detection.Engine,
            ShowDot = false,
            CustomColors = () => (UiTheme.AccentText, UiTheme.Selection, UiTheme.AccentText)
        };
        enginePill.ResizeToContent();
        sectionBar.Controls.Add(sectionTitle);
        sectionBar.Controls.Add(enginePill);
        layout.Controls.Add(sectionBar, 0, 4);

        UiTheme.Grid(folders);
        folders.RowTemplate.Height = 64;
        folders.Columns.Add(new DataGridViewCheckBoxColumn { Name = "selected", HeaderText = "", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 46 });
        folders.Columns.Add("path", "フォルダ / 検出の理由");
        folders.Columns.Add("files", "内容");
        folders.Columns.Add("updated", "最終更新");
        folders.Columns["files"]!.AutoSizeMode = folders.Columns["updated"]!.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        folders.Columns["files"]!.Width = 114;
        folders.Columns["updated"]!.Width = 108;
        foreach (DataGridViewColumn column in folders.Columns) { column.SortMode = DataGridViewColumnSortMode.NotSortable; column.ReadOnly = true; }
        folders.CellPainting += PaintCell;
        folders.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            ToggleRow(e.RowIndex);
        };
        folders.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Space && folders.CurrentRow is { Index: >= 0 } row)
            {
                ToggleRow(row.Index);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        folders.CellMouseEnter += (_, e) => UpdateHover(e.RowIndex);
        folders.MouseLeave += (_, _) => UpdateHover(-1);

        foreach (var candidate in detection.Candidates.OrderByDescending(c => c.HasFiles).ThenByDescending(c => c.LastWriteUtc))
            AddCandidate(candidate, candidate.HasFiles && !detection.Candidates.Any(other => other.HasFiles && other.Path.Length > candidate.Path.Length && SaveLocationValidator.Conflicts(other.Path, other.Pattern, candidate.Path, candidate.Pattern)));

        var bodyCard = new RoundedCard { Dock = DockStyle.Fill, Padding = new(2, 4, 2, 4), Margin = new(0) };
        empty.AutoSize = false; empty.Dock = DockStyle.Fill; empty.TextAlign = ContentAlignment.MiddleCenter;
        bodyCard.Controls.Add(folders);
        bodyCard.Controls.Add(empty);
        layout.Controls.Add(bodyCard, 0, 5);

        selection.Anchor = AnchorStyles.Left;
        layout.Controls.Add(selection, 0, 6);

        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = new(0), BackColor = Color.Transparent };
        actions.ColumnStyles.Add(new(SizeType.Absolute, 158));
        actions.ColumnStyles.Add(new(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 118));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 136));

        var add = UiTheme.Button("フォルダを追加", ButtonVariant.Secondary, UiIcon.Plus);
        add.Dock = DockStyle.Fill;
        add.Click += async (_, _) =>
        {
            using var picker = new FolderBrowserDialog { Description = "セーブの保存フォルダを選んでください", UseDescriptionForTitle = true };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            string chosenPath = picker.SelectedPath;
            string? chosenPattern = null;

            bool containsGameFiles = await Task.Run(() => FolderContainsGameFiles(chosenPath));
            if (containsGameFiles)
            {
                chosenPattern = PromptSavePattern(chosenPath);
                if (chosenPattern is null) return;
            }

            var duplicate = folders.Rows.Cast<DataGridViewRow>().FirstOrDefault(r =>
            {
                var existing = (SaveCandidate)r.Tag!;
                return existing.Path.Equals(chosenPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.Pattern, chosenPattern, StringComparison.OrdinalIgnoreCase);
            });
            if (duplicate is not null) { duplicate.Cells[0].Value = true; folders.CurrentCell = duplicate.Cells["path"]; UpdateSelection(); folders.InvalidateRow(duplicate.Index); return; }

            inspecting = true; add.Enabled = register.Enabled = false; selection.Text = "フォルダの内容を確認しています…";
            try
            {
                var candidate = await Task.Run(() => SaveCandidate.Inspect(chosenPath, chosenPattern is null ? "手動指定" : "手動指定（パターン）", chosenPattern));
                if (!IsDisposed) AddCandidate(candidate, true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or UserError)
            { if (!IsDisposed) MessageBox.Show(this, error.Message, "保存先を確認できませんでした", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { if (!IsDisposed) { inspecting = false; add.Enabled = true; UpdateSelection(); } }
        };

        var cancel = UiTheme.Button("キャンセル", ButtonVariant.Secondary);
        cancel.Dock = DockStyle.Fill;
        cancel.DialogResult = DialogResult.Cancel;

        register.Dock = DockStyle.Fill;
        register.Margin = new(10, 0, 0, 0);
        register.Click += (_, _) => { if (SelectedLocations.Length == 0 || DisplayName.Length == 0) return; DialogResult = DialogResult.OK; Close(); };

        actions.Controls.Add(add, 0, 0);
        actions.Controls.Add(cancel, 2, 0);
        actions.Controls.Add(register, 3, 0);
        layout.Controls.Add(actions, 0, 7);

        Controls.Add(layout);
        CancelButton = cancel;
        AcceptButton = register;
        name.TextChanged += (_, _) => UpdateSelection();
        UpdateSelection();
        Shown += (_, _) => name.FocusInput(selectAll: true);
    }

    private void UpdateHover(int rowIndex)
    {
        if (hoveredRow == rowIndex) return;
        int prev = hoveredRow;
        hoveredRow = rowIndex;
        if (prev >= 0 && prev < folders.RowCount) folders.InvalidateRow(prev);
        if (rowIndex >= 0 && rowIndex < folders.RowCount) folders.InvalidateRow(rowIndex);
        folders.Cursor = rowIndex >= 0 ? Cursors.Hand : Cursors.Default;
    }

    private void ToggleRow(int rowIndex)
    {
        var cell = folders.Rows[rowIndex].Cells[0];
        cell.Value = cell.Value is not true;
        UpdateSelection();
        folders.InvalidateRow(rowIndex);
    }

    private void AddCandidate(SaveCandidate candidate, bool selected)
    {
        string contents = !candidate.Exists ? "未作成" : !candidate.HasFiles ? (candidate.Pattern is null ? "空のフォルダ" : "セーブなし")
            : $"{candidate.FileCount:N0}{(candidate.CountCapped ? "+" : "")} ファイル";
        int index = folders.Rows.Add(selected, candidate.DisplayPath, contents, candidate.LastWriteUtc?.ToLocalTime().ToString("yyyy/MM/dd") ?? "—");
        folders.Rows[index].Tag = candidate;
        folders.Rows[index].Cells["path"].ToolTipText = candidate.DisplayPath + "\n" + candidate.Reason;
        folders.Rows[index].Cells["updated"].ToolTipText = candidate.LastWriteUtc?.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") ?? "更新記録なし";
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (folders.Rows.Cast<DataGridViewRow>().Any(r => r.Tag is null)) return;
        var chosen = SelectedLocations;
        int selected = chosen.Length;
        selection.Text = selected == 0
            ? "バックアップする保存先にチェックを入れてください。"
            : chosen.Any(c => c.Pattern is not null)
                ? $"{selected} か所をバックアップします。ゲームフォルダの保存先は、名前が一致するセーブファイルだけが対象です。"
                : $"{selected} フォルダをバックアップします。フォルダ全体が対象です。";
        register.Enabled = !inspecting && selected > 0 && DisplayName.Length > 0;
        empty.Visible = folders.Rows.Count == 0;
        if (empty.Visible) empty.BringToFront();
    }

    private void PaintCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.Graphics is null || folders.Rows[e.RowIndex].Tag is not SaveCandidate candidate) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        bool isChecked = folders.Rows[e.RowIndex].Cells[0].Value is true;
        bool isSelected = (e.State & DataGridViewElementStates.Selected) != 0;
        bool isHovered = e.RowIndex == hoveredRow;

        Color rowBack = isChecked ? p.AccentSoft : isHovered ? p.Hover : isSelected ? p.SurfaceAlt : p.Surface;
        using (var bg = new SolidBrush(rowBack)) g.FillRectangle(bg, e.CellBounds);
        using (var line = new Pen(p.Line, 1f)) g.DrawLine(line, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);

        if (e.ColumnIndex == 0)
        {
            float boxSize = 18f * scale;
            var box = new RectangleF(e.CellBounds.X + (e.CellBounds.Width - boxSize) / 2f, e.CellBounds.Y + (e.CellBounds.Height - boxSize) / 2f, boxSize, boxSize);
            float radius = 5f * scale;
            if (isChecked)
            {
                using var fill = new SolidBrush(p.Accent);
                UiGraphics.FillRoundRect(g, fill, box, radius);
                using var checkPen = new Pen(p.OnAccent, Math.Max(1.8f, 2f * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(checkPen, [
                    new PointF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f),
                    new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.72f),
                    new PointF(box.X + box.Width * 0.77f, box.Y + box.Height * 0.30f)
                ]);
            }
            else
            {
                using var fill = new SolidBrush(p.SurfaceAlt);
                UiGraphics.FillRoundRect(g, fill, box, radius);
                using var border = new Pen(isHovered ? p.AccentText : p.LineStrong, 1.2f);
                UiGraphics.DrawRoundRect(g, border, box, radius);
            }
            e.Handled = true;
        }
        else if (e.ColumnIndex == 1)
        {
            int inset = (int)Math.Round(8 * scale);
            var first = new Rectangle(e.CellBounds.X + inset, e.CellBounds.Y + (int)Math.Round(10 * scale), e.CellBounds.Width - inset * 2, e.CellBounds.Height / 2 - (int)Math.Round(6 * scale));
            var second = new Rectangle(first.X, e.CellBounds.Y + e.CellBounds.Height / 2 + (int)Math.Round(2 * scale), first.Width, e.CellBounds.Height / 2 - (int)Math.Round(8 * scale));
            using var titleFont = UiTheme.Font(9.5f, candidate.HasFiles ? FontStyle.Bold : FontStyle.Regular);
            using var small = UiTheme.Font(8.5f);
            TextRenderer.DrawText(g, candidate.DisplayPath, titleFont, first, candidate.HasFiles ? p.Ink : p.Muted,
                TextFormatFlags.PathEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, candidate.Reason, small, second, p.Muted,
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            e.Handled = true;
        }
        else if (e.ColumnIndex == 2)
        {
            string text = e.FormattedValue?.ToString() ?? "";
            using var font = UiTheme.Font(8.5f, candidate.HasFiles ? FontStyle.Bold : FontStyle.Regular);
            if (candidate.HasFiles)
            {
                int pillH = (int)Math.Round(24 * scale);
                int padX = (int)Math.Round(8 * scale);
                var pill = new RectangleF(e.CellBounds.X + padX, e.CellBounds.Y + (e.CellBounds.Height - pillH) / 2f, e.CellBounds.Width - padX * 2, pillH);
                using var fill = new SolidBrush(p.GreenBack);
                UiGraphics.FillRoundRect(g, fill, pill, pillH / 2f);
                TextRenderer.DrawText(g, text, font, Rectangle.Round(pill), p.Green,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(g, text, font, e.CellBounds, p.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            e.Handled = true;
        }
        else if (e.ColumnIndex == 3)
        {
            string text = e.FormattedValue?.ToString() ?? "—";
            using var font = UiTheme.Font(9f);
            TextRenderer.DrawText(g, text, font, e.CellBounds, candidate.HasFiles ? p.Ink : p.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            e.Handled = true;
        }
    }

    private static bool FolderContainsGameFiles(string path)
    {
        try
        {
            return Directory.Exists(path) &&
                Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                    .Take(2000)
                    .Any(f => SaveFiles.GameArchives.Contains(Path.GetExtension(f)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string SuggestPatternForFolder(string path)
    {
        try
        {
            string[] topFiles = Directory.EnumerateFiles(path).Select(Path.GetFileName).Where(n => n is not null).Cast<string>().ToArray();
            if (topFiles.Any(n => n.EndsWith(".sav", StringComparison.OrdinalIgnoreCase))) return "*.sav";
            if (topFiles.Any(n => n.EndsWith(".rvdata2", StringComparison.OrdinalIgnoreCase))) return "Save*.rvdata2";
            if (topFiles.Any(n => n.EndsWith(".rvdata", StringComparison.OrdinalIgnoreCase))) return "Save*.rvdata";
            if (topFiles.Any(n => n.EndsWith(".rxdata", StringComparison.OrdinalIgnoreCase))) return "Save*.rxdata";
            if (topFiles.Any(n => n.EndsWith(".lsd", StringComparison.OrdinalIgnoreCase))) return "Save*.lsd";
            if (topFiles.Any(n => n.StartsWith("save", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))) return "save*.dat";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return "*.sav";
    }

    private string? PromptSavePattern(string folderPath)
    {
        using var dialog = new Form
        {
            Text = "セーブファイルのパターン指定 · Tsuzuri", Icon = UiTheme.AppIcon, ClientSize = new(540, 250), MinimumSize = new(500, 240),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = UiTheme.Font(),
            BackColor = UiTheme.Background, ForeColor = UiTheme.Ink, AutoScaleDimensions = new(96, 96), AutoScaleMode = AutoScaleMode.Dpi
        };
        UiTheme.Window(dialog);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(24, 20, 24, 18), ColumnCount = 1, RowCount = 5, BackColor = UiTheme.Background };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Absolute, 46));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 44));

        var heading = UiTheme.Label("セーブファイルのパターンを指定", 13.5f, bold: true);
        heading.Margin = new(0, 0, 0, 6);
        layout.Controls.Add(heading, 0, 0);

        var desc = UiTheme.Label("このフォルダにはゲーム本体が含まれるため、フォルダ直下のセーブファイルだけをパターンで指定します（複数ある場合は ; で区切れます。例: *.sav;save*.dat）。", 9f, UiTheme.Muted);
        desc.MaximumSize = new(490, 0);
        desc.Margin = new(0, 0, 0, 12);
        layout.Controls.Add(desc, 0, 1);

        var input = new StyledTextBox { Text = SuggestPatternForFolder(folderPath), Dock = DockStyle.Top, Height = 38, AccessibleName = "セーブファイルのパターン" };
        layout.Controls.Add(input, 0, 2);

        var preview = UiTheme.Label("", 8.8f, UiTheme.Muted);
        preview.Margin = new(2, 4, 0, 0);
        layout.Controls.Add(preview, 0, 3);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new(0), Padding = new(0, 6, 0, 0), BackColor = Color.Transparent };
        var ok = UiTheme.Button("追加する", ButtonVariant.Primary);
        ok.Size = new(116, 36);
        var cancel = UiTheme.Button("キャンセル", ButtonVariant.Secondary);
        cancel.Size = new(108, 36);
        cancel.Margin = new(0, 0, 8, 0);
        cancel.DialogResult = DialogResult.Cancel;

        void ValidateInput()
        {
            string pat = input.Text.Trim();
            try
            {
                SaveFiles.ValidatePattern(pat);
                int count = SaveFiles.Matching(folderPath, pat).Count();
                preview.Text = count > 0 ? $"現在 {count} 件のファイルが一致しています。" : "現在一致するファイルは 0 件です（初回セーブ前でも登録できます）。";
                preview.ForeColor = count > 0 ? UiTheme.Green : UiTheme.Muted;
                ok.Enabled = true;
            }
            catch (Exception err) when (err is UserError or IOException or UnauthorizedAccessException)
            {
                preview.Text = err is UserError ? err.Message : "フォルダを読み取れませんでした。アクセス権を確認してください。";
                preview.ForeColor = UiTheme.Red;
                ok.Enabled = false;
            }
        }

        input.TextChanged += (_, _) => ValidateInput();
        ok.Click += (_, _) => { dialog.DialogResult = DialogResult.OK; dialog.Close(); };
        ValidateInput();

        actions.Controls.Add(ok);
        actions.Controls.Add(cancel);
        layout.Controls.Add(actions, 0, 4);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => input.FocusInput(selectAll: true);
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text.Trim() : null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }
}
