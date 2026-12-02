using System.Drawing.Drawing2D;

namespace VNsave.App;

public sealed partial class MainForm
{
    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new(0), BackColor = UiTheme.Background };
        root.RowStyles.Add(new(SizeType.Absolute, 64));  // Top header
        root.RowStyles.Add(new(SizeType.Absolute, 1));   // Header divider
        root.RowStyles.Add(new(SizeType.Percent, 100));  // Main workspace
        root.RowStyles.Add(new(SizeType.Absolute, 42));  // Bottom status bar

        // Header bar (Surface background, crisp identity & unified right controls)
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0), Padding = new(24, 0, 24, 0), BackColor = UiTheme.Surface };
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.AutoSize));

        var brand = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(0), BackColor = Color.Transparent };
        var brandLogo = new PictureBox { Image = UiTheme.AppImageSmall, Size = new(28, 28), SizeMode = PictureBoxSizeMode.Zoom, Margin = new(0, 3, 10, 0), BackColor = Color.Transparent };
        var brandName = UiTheme.Label("Tsuzuri", 16.5f, bold: true);
        brandName.Margin = new(0, 1, 10, 0);
        versionPill.Font = UiTheme.Font(8f, FontStyle.Bold);
        versionPill.ResizeToContent();
        versionPill.Margin = new(0, 6, 0, 0);
        brand.Controls.Add(brandLogo);
        brand.Controls.Add(brandName);
        brand.Controls.Add(versionPill);

        var headerRight = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true, Anchor = AnchorStyles.Right, Margin = new(0), BackColor = Color.Transparent };
        connection.Size = new(196, 36);
        connection.CornerRadius = 100;
        connection.Margin = new(0, 0, 10, 0);
        theme.Size = new(36, 36);
        theme.CornerRadius = 9;
        headerRight.Controls.Add(connection);
        headerRight.Controls.Add(theme);

        header.Controls.Add(brand, 0, 0);
        header.Controls.Add(headerRight, 1, 0);

        var headerDivider = new Panel { Dock = DockStyle.Fill, Margin = new(0), BackColor = UiTheme.Line };

        // Main two-pane workspace
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0), Padding = new(24, 18, 24, 14), BackColor = UiTheme.Background };
        content.ColumnStyles.Add(new(SizeType.Percent, 58));
        content.ColumnStyles.Add(new(SizeType.Percent, 42));
        content.Controls.Add(BuildLibrary(), 0, 0);
        content.Controls.Add(BuildDetails(), 1, 0);

        // Compact footer bar
        var footerWrap = new Panel { Dock = DockStyle.Fill, Margin = new(0), BackColor = UiTheme.Surface };
        var footerDivider = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = UiTheme.Line };
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = new(0), Padding = new(24, 0, 20, 0), BackColor = UiTheme.Surface };
        footer.ColumnStyles.Add(new(SizeType.AutoSize));
        footer.ColumnStyles.Add(new(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new(SizeType.AutoSize));
        footer.ColumnStyles.Add(new(SizeType.AutoSize));

        activityPill.Anchor = AnchorStyles.Left;
        activityPill.Margin = new(0, 0, 10, 0);
        activityPill.ResizeToContent();
        result.AutoSize = false;
        result.Dock = DockStyle.Fill;
        result.TextAlign = ContentAlignment.MiddleLeft;
        result.AutoEllipsis = true;
        errorDetails.Size = new(56, 28);
        errorDetails.CornerRadius = 6;
        errorDetails.Font = UiTheme.Font(8.5f, FontStyle.Bold);
        errorDetails.Anchor = AnchorStyles.Right;
        errorDetails.Margin = new(8, 0, 4, 0);
        errorDetails.Visible = false;
        openLog.Size = new(52, 28);
        openLog.CornerRadius = 6;
        openLog.Font = UiTheme.Font(8.5f);
        openLog.Anchor = AnchorStyles.Right;
        openLog.Margin = new(4, 0, 0, 0);

        footer.Controls.Add(activityPill, 0, 0);
        footer.Controls.Add(result, 1, 0);
        footer.Controls.Add(errorDetails, 2, 0);
        footer.Controls.Add(openLog, 3, 0);

        footerWrap.Controls.Add(footer);
        footerWrap.Controls.Add(progress);
        footerWrap.Controls.Add(footerDivider);

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(headerDivider, 0, 1);
        root.Controls.Add(content, 0, 2);
        root.Controls.Add(footerWrap, 0, 3);
        Controls.Add(root);
    }

    private Control BuildLibrary()
    {
        var library = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new(0, 0, 20, 0), BackColor = Color.Transparent };
        library.RowStyles.Add(new(SizeType.Absolute, 42));  // Title + Refresh + Add
        library.RowStyles.Add(new(SizeType.Absolute, 46));  // Segmented filter + Search + Sort
        library.RowStyles.Add(new(SizeType.Percent, 100));  // Game list card
        library.RowStyles.Add(new(SizeType.Absolute, 26));  // Subtle footer count

        // Row 0: Title + actions
        var topBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new(0), BackColor = Color.Transparent };
        topBar.ColumnStyles.Add(new(SizeType.Percent, 100));
        topBar.ColumnStyles.Add(new(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new(SizeType.AutoSize));

        var headingWrap = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(0), BackColor = Color.Transparent };
        var heading = UiTheme.Label("ライブラリ", 15, bold: true);
        heading.Margin = new(0, 1, 10, 0);
        libraryCountPill.Margin = new(0, 4, 0, 0);
        libraryCountPill.ResizeToContent();
        headingWrap.Controls.Add(heading);
        headingWrap.Controls.Add(libraryCountPill);

        refresh.Size = new(82, 36);
        refresh.Anchor = AnchorStyles.Right;
        refresh.Margin = new(0, 0, 8, 0);
        add.Size = new(138, 36);
        add.Anchor = AnchorStyles.Right;
        add.Margin = new(0);

        topBar.Controls.Add(headingWrap, 0, 0);
        topBar.Controls.Add(refresh, 1, 0);
        topBar.Controls.Add(add, 2, 0);

        // Row 1: Filter pills + Search + Sort
        var controlsBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new(0, 6, 0, 6), BackColor = Color.Transparent };
        controlsBar.ColumnStyles.Add(new(SizeType.Absolute, 230));
        controlsBar.ColumnStyles.Add(new(SizeType.Percent, 100));
        controlsBar.ColumnStyles.Add(new(SizeType.Absolute, 126));

        filter.SetItems(["すべて", "この PC", "要確認"]);
        filter.Dock = DockStyle.Fill;
        filter.Margin = new(0, 0, 10, 0);
        tips.SetToolTip(filter, "表示するゲームを絞り込み");

        search.Dock = DockStyle.Fill;
        search.Margin = new(0, 0, 8, 0);

        sortButton.Dock = DockStyle.Fill;
        sortButton.Font = UiTheme.Font(8.8f);
        sortButton.CornerRadius = 8;

        controlsBar.Controls.Add(filter, 0, 0);
        controlsBar.Controls.Add(search, 1, 0);
        controlsBar.Controls.Add(sortButton, 2, 0);

        // Row 2: Rounded card hosting the LibraryGrid
        UiTheme.Grid(grid);
        grid.ColumnHeadersVisible = false;
        grid.RowTemplate.Height = 72;

        var iconColumn = new DataGridViewImageColumn
        {
            Name = "icon", HeaderText = "", ImageLayout = DataGridViewImageCellLayout.Zoom,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 62, Resizable = DataGridViewTriState.False
        };
        iconColumn.DefaultCellStyle.NullValue = null;
        grid.Columns.Add(iconColumn);
        grid.Columns.Add("name", "ゲーム");
        grid.Columns.Add("state", "状態");
        grid.Columns.Add("action", "");
        grid.Columns["state"]!.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        grid.Columns["state"]!.Width = 122;
        grid.Columns["action"]!.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        grid.Columns["action"]!.Width = 96;
        foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;

        var listCard = new RoundedCard { Dock = DockStyle.Fill, Padding = new(2, 6, 2, 6), Margin = new(0) };

        // Empty state with emblem and direct CTA
        var emptyContent = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new(28), BackColor = Color.Transparent };
        emptyContent.RowStyles.Add(new(SizeType.Percent, 42));
        emptyContent.RowStyles.Add(new(SizeType.AutoSize));
        emptyContent.RowStyles.Add(new(SizeType.AutoSize));
        emptyContent.RowStyles.Add(new(SizeType.AutoSize));
        emptyContent.RowStyles.Add(new(SizeType.Percent, 58));

        var emptyIcon = new PictureBox { Image = UiTheme.AppImage, Size = new(48, 48), SizeMode = PictureBoxSizeMode.Zoom, Anchor = AnchorStyles.None, Margin = new(0, 0, 0, 12), BackColor = Color.Transparent };
        emptyTitle.Anchor = AnchorStyles.None;
        emptyHint.Anchor = AnchorStyles.None;
        emptyHint.Margin = new(0, 6, 0, 16);
        emptyAction.Size = new(164, 38);
        emptyAction.Anchor = AnchorStyles.None;

        var emptyBody = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, AutoSize = true, Anchor = AnchorStyles.None, BackColor = Color.Transparent };
        emptyBody.Controls.Add(emptyIcon, 0, 0);
        emptyBody.Controls.Add(emptyTitle, 0, 1);
        emptyBody.Controls.Add(emptyHint, 0, 2);
        emptyBody.Controls.Add(emptyAction, 0, 3);
        emptyContent.Controls.Add(emptyBody, 0, 2);
        empty.Controls.Add(emptyContent);

        listCard.Controls.Add(grid);
        listCard.Controls.Add(empty);

        countLabel.Anchor = AnchorStyles.Left;
        countLabel.Margin = new(2, 6, 0, 0);

        library.Controls.Add(topBar, 0, 0);
        library.Controls.Add(controlsBar, 0, 1);
        library.Controls.Add(listCard, 0, 2);
        library.Controls.Add(countLabel, 0, 3);
        return library;
    }

    private Control BuildDetails()
    {
        var scroll = detailScroll;
        var detail = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = 0, Padding = new(20, 18, 20, 10), Margin = new(0), BackColor = UiTheme.Surface
        };
        detail.ColumnStyles.Add(new(SizeType.Percent, 100));

        void Add(Control control, int after = 12)
        {
            int row = detail.RowCount++;
            detail.RowStyles.Add(new(SizeType.AutoSize));
            control.Margin = new(0, 0, 0, after);
            detail.Controls.Add(control, 0, row);
        }

        // Hero: rounded icon + title + status & engine pills
        var hero = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Top, AutoSize = true, Margin = new(0), BackColor = Color.Transparent };
        hero.ColumnStyles.Add(new(SizeType.Absolute, 76));
        hero.ColumnStyles.Add(new(SizeType.Percent, 100));
        glyph.Margin = new(0, 2, 14, 0);

        var names = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, AutoSize = true, Margin = new(0), BackColor = Color.Transparent };
        names.ColumnStyles.Add(new(SizeType.Percent, 100));
        title.Dock = DockStyle.Top;

        var meta = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top, Margin = new(0, 6, 0, 0), BackColor = Color.Transparent };
        badge.Margin = new(0, 0, 8, 2);
        engineChip.Margin = new(0, 0, 0, 2);
        meta.Controls.Add(badge);
        meta.Controls.Add(engineChip);

        names.Controls.Add(title, 0, 0);
        names.Controls.Add(meta, 0, 1);
        names.SizeChanged += (_, _) => title.MaximumSize = new(Math.Max(1, names.ClientSize.Width), 0);

        hero.Controls.Add(glyph, 0, 0);
        hero.Controls.Add(names, 1, 0);
        Add(hero, 12);

        // Multi-line status / error callout banner
        hintBanner.Dock = DockStyle.Top;
        Add(hintBanner, 12);

        // Primary CTA button
        launch.Dock = DockStyle.Top;
        launch.Height = 44;
        launch.CornerRadius = 10;
        launch.Font = UiTheme.Font(10.8f, FontStyle.Bold);
        Add(launch, 8);

        // Contextual relink button (visible only when executable is missing)
        relinkInline.Dock = DockStyle.Top;
        relinkInline.Height = 36;
        relinkInline.CornerRadius = 8;
        relinkInline.Font = UiTheme.Font(9.2f, FontStyle.Bold);
        relinkInline.Visible = false;
        Add(relinkInline, 12);

        // 3 recessed stat tiles
        var stats = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Dock = DockStyle.Top, Height = 62, Margin = new(0), BackColor = Color.Transparent };
        stats.ColumnStyles.Add(new(SizeType.Percent, 36));
        stats.ColumnStyles.Add(new(SizeType.Percent, 32));
        stats.ColumnStyles.Add(new(SizeType.Percent, 32));
        playTimeTile.Dock = DockStyle.Fill; playTimeTile.Margin = new(0, 0, 8, 0);
        lastPlayedTile.Dock = DockStyle.Fill; lastPlayedTile.Margin = new(0, 0, 8, 0);
        lastSyncTile.Dock = DockStyle.Fill;
        stats.Controls.Add(playTimeTile, 0, 0);
        stats.Controls.Add(lastPlayedTile, 1, 0);
        stats.Controls.Add(lastSyncTile, 2, 0);
        Add(stats, 14);

        // Divider
        Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = UiTheme.Line }, 12);

        // Save locations (clickable PathRowControl list with middle PathEllipsis)
        Add(savePathsHeading, 5);
        Add(savePathStack, 8);

        // Executable path row (clickable to open game folder)
        Add(exePathHeading, 5);
        Add(exePathRow, 2);

        scroll.Controls.Add(detail);

        // Outer rounded card with pinned bottom action bar
        var card = new RoundedCard { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 26), Padding = new(1) };
        var cardLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new(0), BackColor = UiTheme.Surface };
        cardLayout.RowStyles.Add(new(SizeType.Percent, 100));
        cardLayout.RowStyles.Add(new(SizeType.Absolute, 1));
        cardLayout.RowStyles.Add(new(SizeType.Absolute, 68));

        var actionsDivider = new Panel { Dock = DockStyle.Fill, Margin = new(0), BackColor = UiTheme.Line };

        var actions = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Height = 38, Dock = DockStyle.Fill, Margin = new(0), BackColor = Color.Transparent };
        actions.ColumnStyles.Add(new(SizeType.Percent, 56));
        actions.ColumnStyles.Add(new(SizeType.Percent, 44));
        saveActions.Dock = DockStyle.Fill; saveActions.Margin = new(0, 0, 10, 0);
        more.Dock = DockStyle.Fill;
        actions.Controls.Add(saveActions, 0, 0);
        actions.Controls.Add(more, 1, 0);

        var footer = new Panel { Dock = DockStyle.Fill, Padding = new(22, 14, 22, 16), Margin = new(0), BackColor = UiTheme.Surface };
        footer.Controls.Add(actions);

        cardLayout.Controls.Add(scroll, 0, 0);
        cardLayout.Controls.Add(actionsDivider, 0, 1);
        cardLayout.Controls.Add(footer, 0, 2);
        card.Controls.Add(cardLayout);
        return card;
    }

    private void PaintCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.Graphics is null || grid.Rows[e.RowIndex].Tag is not Row row) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
        bool hovered = e.RowIndex == hoveredRow;
        Color rowBack = selected ? p.AccentSoft : hovered ? p.Hover : p.Surface;

        using (var bg = new SolidBrush(rowBack)) g.FillRectangle(bg, e.CellBounds);
        // Subtle hairline divider between rows
        using (var line = new Pen(p.Line, 1f))
            g.DrawLine(line, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);

        // Selected row left accent indicator bar on column 0
        if (e.ColumnIndex == 0 && selected)
        {
            float barW = 3.5f * scale;
            float insetY = 12f * scale;
            var bar = new RectangleF(e.CellBounds.X + 4f * scale, e.CellBounds.Y + insetY, barW, Math.Max(12f, e.CellBounds.Height - insetY * 2f));
            using var barBrush = new SolidBrush(p.AccentText);
            UiGraphics.FillRoundRect(g, barBrush, bar, barW / 2f);
        }

        if (e.ColumnIndex == 0)
        {
            int size = (int)Math.Round(40 * scale);
            var box = new RectangleF(
                e.CellBounds.X + (e.CellBounds.Width - size) / 2f + 2f * scale,
                e.CellBounds.Y + (e.CellBounds.Height - size) / 2f,
                size, size);
            using (var tile = new SolidBrush(selected ? p.Surface : p.AccentSoft))
                UiGraphics.FillRoundRect(g, tile, box, 10f * scale);
            using (var border = new Pen(p.Line, 1f))
                UiGraphics.DrawRoundRect(g, border, box, 10f * scale);

            if (IconFor(row) is { } img)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                int inset = (int)Math.Round(6 * scale);
                g.DrawImage(img, new RectangleF(box.X + inset, box.Y + inset, box.Width - inset * 2, box.Height - inset * 2));
            }
            else
            {
                using var font = UiTheme.Font(13, FontStyle.Bold);
                string initial = string.IsNullOrWhiteSpace(row.Cloud.DisplayName) ? "T" : System.Globalization.StringInfo.GetNextTextElement(row.Cloud.DisplayName);
                TextRenderer.DrawText(g, initial, font, Rectangle.Round(box), p.AccentText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            e.Handled = true;
        }
        else if (e.ColumnIndex == 1)
        {
            int padX = (int)Math.Round(8 * scale);
            var bounds = Rectangle.Inflate(e.CellBounds, -padX, 0);
            var top = new Rectangle(bounds.X, bounds.Y + (int)Math.Round(14 * scale), bounds.Width, bounds.Height / 2 - (int)Math.Round(6 * scale));
            var bottom = new Rectangle(bounds.X, e.CellBounds.Y + e.CellBounds.Height / 2 + (int)Math.Round(2 * scale), bounds.Width, e.CellBounds.Height / 2 - (int)Math.Round(6 * scale));
            using var nameFont = UiTheme.Font(10f, FontStyle.Bold);
            using var metaFont = UiTheme.Font(8.5f);
            TextRenderer.DrawText(g, row.Cloud.DisplayName, nameFont, top, p.Ink,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, PlaySummary(row), metaFont, bottom, p.Muted,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            e.Handled = true;
        }
        else if (e.ColumnIndex == 2)
        {
            var (fore, back, dot) = UiTheme.StatusColors(row.Status);
            int insetX = (int)Math.Round(6 * scale);
            int pillH = (int)Math.Round(26 * scale);
            var pill = new RectangleF(e.CellBounds.X + insetX, e.CellBounds.Y + (e.CellBounds.Height - pillH) / 2f, e.CellBounds.Width - insetX * 2, pillH);
            using (var fill = new SolidBrush(back)) UiGraphics.FillRoundRect(g, fill, pill, pillH / 2f);

            using var font = UiTheme.Font(8.5f, FontStyle.Bold);
            int dotD = (int)Math.Round(6 * scale);
            int gap = (int)Math.Round(5 * scale);
            int textW = Math.Min((int)pill.Width - dotD - gap - (int)Math.Round(12 * scale),
                TextRenderer.MeasureText(g, row.Status, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width);
            int totalW = dotD + gap + textW;
            float startX = pill.X + Math.Max(6f * scale, (pill.Width - totalW) / 2f);

            using (var dotBrush = new SolidBrush(dot))
                g.FillEllipse(dotBrush, startX, pill.Y + (pill.Height - dotD) / 2f, dotD, dotD);

            var textRect = new Rectangle((int)Math.Round(startX + dotD + gap), (int)pill.Y, textW + 4, pillH);
            TextRenderer.DrawText(g, row.Status, font, textRect, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            e.Handled = true;
        }
        else if (e.ColumnIndex == 3)
        {
            var (text, enabled) = RowAction(row);
            bool setup = row.Local is null;
            bool actionHot = hovered && hoveredAction && enabled;
            int insetX = (int)Math.Round(8 * scale);
            int btnH = (int)Math.Round(32 * scale);
            var box = new RectangleF(e.CellBounds.X + insetX, e.CellBounds.Y + (e.CellBounds.Height - btnH) / 2f, e.CellBounds.Width - insetX * 2, btnH);
            float radius = 8f * scale;

            Color fill, fore;
            Color? border = null;
            if (!enabled)
            {
                fill = p.SurfaceAlt;
                fore = p.Muted;
            }
            else if (setup)
            {
                fill = actionHot ? p.AccentSoftHover : p.AccentSoft;
                fore = p.AccentText;
            }
            else
            {
                fill = actionHot ? p.Accent : (selected ? p.Surface : p.Surface);
                fore = actionHot ? p.OnAccent : p.AccentText;
                border = actionHot ? null : p.LineStrong;
            }

            using (var fillBrush = new SolidBrush(fill)) UiGraphics.FillRoundRect(g, fillBrush, box, radius);
            if (border is { } bColor)
            {
                using var pen = new Pen(bColor, 1f);
                UiGraphics.DrawRoundRect(g, pen, box, radius);
            }

            using var font = UiTheme.Font(8.8f, FontStyle.Bold);
            if (!setup && text == "起動")
            {
                int iconS = (int)Math.Round(11 * scale);
                int gap = (int)Math.Round(5 * scale);
                int tw = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
                float sx = box.X + (box.Width - (iconS + gap + tw)) / 2f;
                UiGraphics.DrawIcon(g, UiIcon.Play, new RectangleF(sx, box.Y + (box.Height - iconS) / 2f, iconS, iconS), fore, scale);
                TextRenderer.DrawText(g, text, font, new Rectangle((int)Math.Round(sx + iconS + gap), (int)box.Y, tw + 4, btnH), fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
            else
            {
                TextRenderer.DrawText(g, text, font, Rectangle.Round(box), fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            e.Handled = true;
        }
    }
}
