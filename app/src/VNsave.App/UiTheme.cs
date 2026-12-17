using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace VNsave.App;

internal interface IThemeable
{
    void ApplyTheme();
}

internal sealed record Palette(
    Color Background,
    Color Surface,
    Color SurfaceAlt,
    Color Hover,
    Color Ink,
    Color Muted,
    Color Line,
    Color LineStrong,
    Color Accent,
    Color OnAccent,
    Color AccentHover,
    Color AccentPressed,
    Color AccentText,
    Color AccentSoft,
    Color AccentSoftHover,
    Color Green,
    Color GreenBack,
    Color Amber,
    Color AmberBack,
    Color Red,
    Color RedBack);

internal static class UiTheme
{
    // Harmonized with Tsuzuri's icon emblem (#40375F deep muted plum-indigo + #F6F3EB warm ivory).
    // Every foreground/background pair maintains WCAG AA (>= 4.5:1) contrast.
    public static readonly Palette Light = new(
        Background: Color.FromArgb(245, 244, 248),      // #F5F4F8 warm alabaster slate
        Surface: Color.FromArgb(255, 255, 255),         // #FFFFFF elevated card
        SurfaceAlt: Color.FromArgb(247, 246, 251),      // #F7F6FB recessed tile / input
        Hover: Color.FromArgb(241, 239, 248),           // #F1EFF8 subtle row/button hover
        Ink: Color.FromArgb(30, 28, 46),                // #1E1C2E deep indigo-charcoal
        Muted: Color.FromArgb(100, 98, 122),            // #64627A calm slate-plum
        Line: Color.FromArgb(229, 227, 238),            // #E5E3EE hairline divider
        LineStrong: Color.FromArgb(208, 205, 224),      // #D0CDE0 crisp control border
        Accent: Color.FromArgb(76, 66, 120),            // #4C4278 Tsuzuri plum-indigo
        OnAccent: Color.FromArgb(250, 249, 245),        // #FAF9F5 warm ivory
        AccentHover: Color.FromArgb(63, 54, 102),       // #3F3666
        AccentPressed: Color.FromArgb(51, 43, 84),      // #332B54
        AccentText: Color.FromArgb(76, 66, 120),        // #4C4278 accent ink on light
        AccentSoft: Color.FromArgb(236, 234, 247),      // #ECEAF7 selected row / tint
        AccentSoftHover: Color.FromArgb(225, 222, 242), // #E1DEF2
        Green: Color.FromArgb(25, 111, 82),             // #196F52
        GreenBack: Color.FromArgb(228, 245, 238),       // #E4F5EE
        Amber: Color.FromArgb(148, 88, 16),             // #945810
        AmberBack: Color.FromArgb(253, 243, 224),       // #FDF3E0
        Red: Color.FromArgb(176, 48, 64),               // #B03040
        RedBack: Color.FromArgb(253, 235, 238));        // #FDEBEE

    public static readonly Palette Night = new(
        Background: Color.FromArgb(20, 19, 27),         // #14131B deep night-indigo
        Surface: Color.FromArgb(29, 28, 39),            // #1D1C27 elevated dark card
        SurfaceAlt: Color.FromArgb(37, 36, 51),         // #252433 recessed tile / input
        Hover: Color.FromArgb(42, 41, 58),              // #2A293A gentle hover
        Ink: Color.FromArgb(236, 234, 242),             // #ECEAF2 soft warm off-white
        Muted: Color.FromArgb(152, 149, 174),           // #9895AE calm lavender-gray
        Line: Color.FromArgb(48, 46, 66),               // #302E42 hairline divider
        LineStrong: Color.FromArgb(66, 63, 90),         // #423F5A crisp control border
        Accent: Color.FromArgb(104, 90, 184),           // #685AB8 calm rich wisteria-indigo (5.4:1 with OnAccent)
        OnAccent: Color.FromArgb(250, 249, 245),        // #FAF9F5 warm ivory
        AccentHover: Color.FromArgb(118, 104, 199),     // #7668C7
        AccentPressed: Color.FromArgb(90, 76, 166),     // #5A4CA6
        AccentText: Color.FromArgb(182, 172, 248),      // #B6ACF8 high-legibility accent text on dark
        AccentSoft: Color.FromArgb(44, 41, 69),         // #2C2945 selected row / tint
        AccentSoftHover: Color.FromArgb(53, 49, 82),    // #353152
        Green: Color.FromArgb(106, 210, 163),           // #6AD2A3
        GreenBack: Color.FromArgb(25, 53, 44),          // #19352C
        Amber: Color.FromArgb(240, 186, 101),           // #F0BA65
        AmberBack: Color.FromArgb(59, 45, 24),          // #3B2D18
        Red: Color.FromArgb(242, 138, 150),             // #F28A96
        RedBack: Color.FromArgb(63, 31, 38));           // #3F1F26

    public static Palette Current { get; private set; } = Light;
    public static bool Dark => Current == Night;

    public static Color Background => Current.Background;
    public static Color Surface => Current.Surface;
    public static Color SurfaceAlt => Current.SurfaceAlt;
    public static Color Hover => Current.Hover;
    public static Color Ink => Current.Ink;
    public static Color Muted => Current.Muted;
    public static Color Line => Current.Line;
    public static Color LineStrong => Current.LineStrong;
    public static Color Accent => Current.Accent;
    public static Color OnAccent => Current.OnAccent;
    public static Color AccentText => Current.AccentText;
    public static Color Selection => Current.AccentSoft;
    public static Color Green => Current.Green;
    public static Color Amber => Current.Amber;
    public static Color Red => Current.Red;

    public static readonly Icon AppIcon = new(Resource("Tsuzuri.ico"));
    public static readonly Image AppImage = new Icon(Resource("Tsuzuri.ico"), 64, 64).ToBitmap();
    public static readonly Image AppImageSmall = new Icon(Resource("Tsuzuri.ico"), 32, 32).ToBitmap();

    public static Stream Resource(string name) =>
        typeof(UiTheme).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name + " is not embedded.");

    // Per-PC theme preference beside games.json; falls back to Windows app mode when unset.
    private static string PreferencePath(string root) => Path.Combine(root, "theme.txt");

    public static void Load(string root)
    {
        bool dark;
        try { dark = File.ReadAllText(PreferencePath(root)).Trim() == "dark"; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        }
        Current = dark ? Night : Light;
    }

    public static void Toggle(string root)
    {
        Current = Dark ? Light : Night;
        try { File.WriteAllText(PreferencePath(root), Dark ? "dark" : "light"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public static Font Font(float size = 10, FontStyle style = FontStyle.Regular) => new("Yu Gothic UI", size, style);

    public static Label Label(string text, float size = 10, Color? color = null, bool bold = false) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = color ?? Ink,
        BackColor = Color.Transparent,
        Font = Font(size, bold ? FontStyle.Bold : FontStyle.Regular),
        Margin = new(0),
        UseMnemonic = false
    };

    public static RoundedButton Button(string text, ButtonVariant variant = ButtonVariant.Secondary, UiIcon icon = UiIcon.None) => new()
    {
        Text = text,
        Variant = variant,
        Glyph = icon,
        Size = new(132, 38),
        Font = Font(9.5f, variant == ButtonVariant.Primary ? FontStyle.Bold : FontStyle.Regular)
    };

    public static void Grid(DataGridView grid)
    {
        grid.Dock = DockStyle.Fill;
        grid.BackgroundColor = Surface;
        grid.BorderStyle = BorderStyle.None;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.AllowUserToResizeColumns = false;
        grid.RowHeadersVisible = false;
        grid.MultiSelect = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.GridColor = Line;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersHeight = 34;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersDefaultCellStyle = new()
        {
            BackColor = Surface,
            ForeColor = Muted,
            Font = Font(8.5f, FontStyle.Bold),
            Padding = new(8, 0, 0, 0),
            SelectionBackColor = Surface,
            SelectionForeColor = Muted
        };
        grid.DefaultCellStyle = new()
        {
            BackColor = Surface,
            ForeColor = Ink,
            Font = Font(9.5f),
            SelectionBackColor = Selection,
            SelectionForeColor = Ink,
            Padding = new(8, 0, 8, 0),
            NullValue = ""
        };
        grid.RowTemplate.Height = 72;
        grid.ShowCellToolTips = true;
    }

    public static ContextMenuStrip Menu()
    {
        var menu = new ContextMenuStrip
        {
            Font = Font(9.5f),
            BackColor = Surface,
            ForeColor = Ink,
            ShowImageMargin = false,
            Padding = new(5),
            Renderer = new TsuzuriMenuRenderer()
        };
        return menu;
    }

    public static void ApplyMenuTheme(ToolStrip strip)
    {
        strip.BackColor = Surface;
        strip.ForeColor = Ink;
        strip.Renderer = new TsuzuriMenuRenderer();
        foreach (ToolStripItem item in strip.Items)
        {
            if (item is ToolStripMenuItem menuItem && menuItem.HasDropDownItems)
            {
                menuItem.DropDown.BackColor = Surface;
                menuItem.DropDown.ForeColor = Ink;
                menuItem.DropDown.Renderer = new TsuzuriMenuRenderer();
            }
        }
    }

    private sealed class TsuzuriMenuRenderer() : ToolStripProfessionalRenderer(new MenuColors())
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Surface);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(LineStrong);
            e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            using var path = UiGraphics.RoundRect(rect, 6);
            using var brush = new SolidBrush(Hover);
            e.Graphics.FillPath(brush, path);
        }

        // The default mark is a dark image on a highlighted box, which the night palette hides.
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            float size = Math.Min(e.ImageRectangle.Width, e.ImageRectangle.Height);
            float x = e.ImageRectangle.X + (e.ImageRectangle.Width - size) / 2f, y = (e.Item.Height - size) / 2f;
            using var pen = new Pen(AccentText, Math.Max(1.6f, size / 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, [new PointF(x + size * 0.22f, y + size * 0.52f), new PointF(x + size * 0.42f, y + size * 0.70f), new PointF(x + size * 0.78f, y + size * 0.30f)]);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Line);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled) e.TextColor = Muted;
            else if (e.TextColor.ToArgb() != Red.ToArgb() && e.TextColor.ToArgb() != Light.Red.ToArgb() && e.TextColor.ToArgb() != Night.Red.ToArgb())
                e.TextColor = Ink;
            else e.TextColor = Red;
            base.OnRenderItemText(e);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color MenuBorder => LineStrong;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
    }

    public static (Color Fore, Color Back, Color Dot) StatusColors(string text) => text switch
    {
        "準備完了" => (Green, Current.GreenBack, Green),
        "未送信あり" => (Amber, Current.AmberBack, Amber),
        "エラー" or "実行ファイル不明" => (Red, Current.RedBack, Red),
        "プレイ中" or "同期中" => (AccentText, Selection, AccentText),
        _ => (Muted, SurfaceAlt, Muted)
    };

    public static void Window(Form form)
    {
        form.HandleCreated += (_, _) => { if (Dark) TitleBar(form); };
        form.Shown += (_, _) => { if (Dark) ScrollBars(form); };
    }

    private static void TitleBar(Form form)
    {
        int dark = Dark ? 1 : 0;
        _ = DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int));
    }

    private static void ScrollBars(Control root)
    {
        foreach (Control child in root.Controls) ScrollBars(child);
        if (root is ScrollBar or ScrollableControl { AutoScroll: true } or DataGridView)
            _ = SetWindowTheme(root.Handle, Dark ? "DarkMode_Explorer" : null, null);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr window, string? application, string? classes);

    public static void Restyle(Control root, Palette from)
    {
        foreach (Control child in root.Controls) Restyle(child, from);
        if (root is IThemeable themeable)
        {
            themeable.ApplyTheme();
        }
        else
        {
            if (Swap(root.BackColor, from, BackRoles) is { } back) root.BackColor = back;
            if (Swap(root.ForeColor, from, ForeRoles) is { } fore) root.ForeColor = fore;
        }
        if (root is DataGridView grid)
        {
            grid.BackgroundColor = Surface;
            grid.GridColor = Line;
            grid.DefaultCellStyle = Restyle(grid.DefaultCellStyle, from);
            grid.ColumnHeadersDefaultCellStyle = Restyle(grid.ColumnHeadersDefaultCellStyle, from);
        }
        if (root is ToolStrip strip)
        {
            foreach (ToolStripItem item in strip.Items)
                if (Swap(item.ForeColor, from, ForeRoles) is { } itemFore) item.ForeColor = itemFore;
            ApplyMenuTheme(strip);
        }
        if (root is Form form) { TitleBar(form); ScrollBars(form); }
        root.Invalidate();
    }

    private static DataGridViewCellStyle Restyle(DataGridViewCellStyle source, Palette from)
    {
        var style = new DataGridViewCellStyle(source);
        if (Swap(style.BackColor, from, BackRoles) is { } back) style.BackColor = back;
        if (Swap(style.SelectionBackColor, from, BackRoles) is { } selected) style.SelectionBackColor = selected;
        if (Swap(style.ForeColor, from, ForeRoles) is { } fore) style.ForeColor = fore;
        if (Swap(style.SelectionForeColor, from, ForeRoles) is { } selectedFore) style.SelectionForeColor = selectedFore;
        return style;
    }

    private static readonly Func<Palette, Color>[] BackRoles =
    [
        p => p.Background, p => p.Surface, p => p.SurfaceAlt, p => p.Hover,
        p => p.Line, p => p.LineStrong, p => p.Accent, p => p.AccentHover, p => p.AccentPressed,
        p => p.AccentSoft, p => p.AccentSoftHover, p => p.GreenBack, p => p.AmberBack, p => p.RedBack
    ];

    private static readonly Func<Palette, Color>[] ForeRoles =
    [
        p => p.Ink, p => p.Muted, p => p.Accent, p => p.AccentText, p => p.OnAccent,
        p => p.Green, p => p.Amber, p => p.Red
    ];

    private static Color? Swap(Color color, Palette from, Func<Palette, Color>[] roles) =>
        roles.FirstOrDefault(role => role(from).ToArgb() == color.ToArgb()) is { } match ? match(Current) : null;
}

internal static class UiGraphics
{
    public static Color OpaqueBackColor(Control control, Color fallback)
    {
        for (Control? p = control.Parent; p is not null; p = p.Parent)
            if (p.BackColor.A == 255) return p.BackColor;
        return fallback;
    }

    public static GraphicsPath RoundRect(RectangleF bounds, float radius)
    {
        float r = Math.Max(0.5f, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f));
        float d = r * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRoundRect(Graphics g, Brush brush, RectangleF bounds, float radius)
    {
        using var path = RoundRect(bounds, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundRect(Graphics g, Pen pen, RectangleF bounds, float radius)
    {
        using var path = RoundRect(bounds, radius);
        g.DrawPath(pen, path);
    }

    public static void DrawIcon(Graphics g, UiIcon icon, RectangleF bounds, Color color, float dpiScale = 1f)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float s = Math.Min(bounds.Width, bounds.Height);
        float stroke = Math.Max(1.4f, 1.6f * dpiScale);

        switch (icon)
        {
            case UiIcon.Play:
            {
                float r = s * 0.36f;
                using var brush = new SolidBrush(color);
                g.FillPolygon(brush, [
                    new PointF(cx - r * 0.65f, cy - r),
                    new PointF(cx + r * 1.05f, cy),
                    new PointF(cx - r * 0.65f, cy + r)
                ]);
                break;
            }
            case UiIcon.Plus:
            {
                float r = s * 0.36f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, cx - r, cy, cx + r, cy);
                g.DrawLine(pen, cx, cy - r, cx, cy + r);
                break;
            }
            case UiIcon.Refresh:
            {
                float r = s * 0.36f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                var arc = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);
                g.DrawArc(pen, arc, -55, 290);
                // Arrowhead at top-right of arc
                float ax = cx + r * 0.65f;
                float ay = cy - r * 0.78f;
                float head = s * 0.17f;
                g.DrawLine(pen, ax, ay, ax - head * 1.2f, ay - head * 0.2f);
                g.DrawLine(pen, ax, ay, ax + head * 0.25f, ay - head * 1.15f);
                break;
            }
            case UiIcon.Moon:
            {
                float r = s * 0.36f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var path = new GraphicsPath();
                path.AddArc(cx - r, cy - r, r * 2f, r * 2f, 40, 235);
                path.AddArc(cx - r * 0.45f, cy - r * 1.12f, r * 1.65f, r * 1.65f, 225, -135);
                path.CloseFigure();
                g.DrawPath(pen, path);
                break;
            }
            case UiIcon.Sun:
            {
                float r = s * 0.2f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
                float r1 = s * 0.31f, r2 = s * 0.43f;
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    float cos = (float)Math.Cos(a), sin = (float)Math.Sin(a);
                    g.DrawLine(pen, cx + cos * r1, cy + sin * r1, cx + cos * r2, cy + sin * r2);
                }
                break;
            }
            case UiIcon.Search:
            {
                float r = s * 0.27f;
                float ocx = cx - s * 0.08f, ocy = cy - s * 0.08f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawEllipse(pen, ocx - r, ocy - r, r * 2f, r * 2f);
                g.DrawLine(pen, ocx + r * 0.72f, ocy + r * 0.72f, cx + s * 0.38f, cy + s * 0.38f);
                break;
            }
            case UiIcon.ChevronDown:
            {
                float w = s * 0.26f, h = s * 0.14f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, [new PointF(cx - w, cy - h), new PointF(cx, cy + h), new PointF(cx + w, cy - h)]);
                break;
            }
            case UiIcon.Folder:
            {
                float w = s * 0.76f, h = s * 0.56f;
                float x = cx - w / 2f, y = cy - h / 2f;
                using var pen = new Pen(color, stroke) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var path = new GraphicsPath();
                path.AddLine(x, y + h * 0.22f, x, y + h);
                path.AddLine(x, y + h, x + w, y + h);
                path.AddLine(x + w, y + h, x + w, y + h * 0.22f);
                path.AddLine(x + w, y + h * 0.22f, x + w * 0.45f, y + h * 0.22f);
                path.AddLine(x + w * 0.45f, y + h * 0.22f, x + w * 0.34f, y);
                path.AddLine(x + w * 0.34f, y, x, y);
                path.CloseFigure();
                g.DrawPath(pen, path);
                break;
            }
            case UiIcon.Close:
            {
                float r = s * 0.26f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                g.DrawLine(pen, cx + r, cy - r, cx - r, cy + r);
                break;
            }
            case UiIcon.Sort:
            {
                float w = s * 0.34f, h = s * 0.26f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, cx - w, cy - h, cx + w, cy - h);
                g.DrawLine(pen, cx - w, cy, cx + w * 0.4f, cy);
                g.DrawLine(pen, cx - w, cy + h, cx - w * 0.1f, cy + h);
                break;
            }
            case UiIcon.ArrowRight:
            {
                float r = s * 0.32f;
                using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLine(pen, cx - r, cy, cx + r, cy);
                g.DrawLines(pen, [new PointF(cx + r * 0.2f, cy - r * 0.7f), new PointF(cx + r, cy), new PointF(cx + r * 0.2f, cy + r * 0.7f)]);
                break;
            }
        }
    }
}
