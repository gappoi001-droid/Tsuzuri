using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace VNsave.App;

internal enum UiIcon
{
    None,
    Play,
    Plus,
    Refresh,
    Moon,
    Sun,
    Search,
    ChevronDown,
    Folder,
    Close,
    Sort,
    ArrowRight
}

internal enum ButtonVariant
{
    Primary,
    Secondary,
    Ghost,
    Soft
}

internal sealed class RoundedButton : Button, IThemeable
{
    private bool hovered;
    private bool pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ButtonVariant Variant { get; set; } = ButtonVariant.Secondary;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public UiIcon Glyph { get; set; } = UiIcon.None;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowChevron { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<Color>? StatusDotColor { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius { get; set; } = 8;

    public RoundedButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        Margin = new(0);
        TabStop = true;
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Background);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var p = UiTheme.Current;
        Color fill, fore;
        Color? border = null;

        if (!Enabled)
        {
            fill = Variant == ButtonVariant.Ghost ? Color.Transparent : p.SurfaceAlt;
            fore = p.Muted;
            border = Variant is ButtonVariant.Secondary ? p.Line : null;
        }
        else
        {
            switch (Variant)
            {
                case ButtonVariant.Primary:
                    fill = pressed ? p.AccentPressed : hovered ? p.AccentHover : p.Accent;
                    fore = p.OnAccent;
                    break;
                case ButtonVariant.Soft:
                    fill = pressed ? p.AccentSoftHover : hovered ? p.AccentSoftHover : p.AccentSoft;
                    fore = p.AccentText;
                    break;
                case ButtonVariant.Ghost:
                    fill = pressed ? p.AccentSoft : hovered ? p.Hover : Color.Transparent;
                    fore = p.Ink;
                    break;
                default: // Secondary
                    fill = pressed ? p.AccentSoft : hovered ? p.Hover : p.Surface;
                    fore = p.Ink;
                    border = hovered ? p.AccentText : p.LineStrong;
                    break;
            }
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float radius = CornerRadius >= 100 ? (Height - 1f) / 2f : CornerRadius * scale;

        if (fill != Color.Transparent)
        {
            using var brush = new SolidBrush(fill);
            UiGraphics.FillRoundRect(g, brush, rect, radius);
        }
        if (border is { } bc)
        {
            using var pen = new Pen(bc, 1f);
            UiGraphics.DrawRoundRect(g, pen, rect, radius);
        }
        if (Focused && ShowFocusCues)
        {
            var focusRect = RectangleF.Inflate(rect, -2f, -2f);
            using var focusPen = new Pen(Variant == ButtonVariant.Primary ? p.OnAccent : p.AccentText, 1.2f) { DashStyle = DashStyle.Dot };
            UiGraphics.DrawRoundRect(g, focusPen, focusRect, Math.Max(2f, radius - 2f));
        }

        bool hasText = !string.IsNullOrEmpty(Text);
        bool hasDot = StatusDotColor is not null;
        bool hasIcon = Glyph != UiIcon.None;
        int padX = (int)Math.Round(12 * scale);
        int iconSize = (int)Math.Round(15 * scale);
        int dotSize = (int)Math.Round(8 * scale);
        int gap = (int)Math.Round(7 * scale);
        int chevSize = (int)Math.Round(12 * scale);

        if (!hasText && hasIcon && !hasDot && !ShowChevron)
        {
            var iconRect = new RectangleF((Width - iconSize) / 2f, (Height - iconSize) / 2f, iconSize, iconSize);
            UiGraphics.DrawIcon(g, Glyph, iconRect, fore, scale);
            return;
        }

        int maxTextWidth = Math.Max(16, Width - padX * 2
            - (hasDot ? dotSize + gap : 0)
            - (hasIcon ? iconSize + gap : 0)
            - (ShowChevron ? chevSize + gap : 0));

        Size textSize = hasText
            ? TextRenderer.MeasureText(g, Text, Font, new Size(maxTextWidth, Height), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding)
            : Size.Empty;
        int renderedTextW = Math.Min(maxTextWidth, textSize.Width);
        int totalW = renderedTextW
            + (hasDot ? dotSize + (hasText ? gap : 0) : 0)
            + (hasIcon ? iconSize + (hasText ? gap : 0) : 0)
            + (ShowChevron ? chevSize + gap : 0);

        float x = Math.Max(padX, (Width - totalW) / 2f);
        float cy = Height / 2f;

        if (hasDot)
        {
            using var dotBrush = new SolidBrush(StatusDotColor!());
            g.FillEllipse(dotBrush, x, cy - dotSize / 2f, dotSize, dotSize);
            x += dotSize + gap;
        }
        if (hasIcon)
        {
            UiGraphics.DrawIcon(g, Glyph, new RectangleF(x, cy - iconSize / 2f, iconSize, iconSize), fore, scale);
            x += iconSize + gap;
        }
        if (hasText)
        {
            var textRect = new Rectangle((int)Math.Round(x), 0, renderedTextW + 2, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            x += renderedTextW + gap;
        }
        if (ShowChevron)
        {
            UiGraphics.DrawIcon(g, UiIcon.ChevronDown, new RectangleF(x, cy - chevSize / 2f, chevSize, chevSize), Enabled ? p.Muted : fore, scale);
        }
    }
}

internal sealed class RoundedCard : Panel, IThemeable
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius { get; set; } = 12;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool UseAltSurface { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowBorder { get; set; } = true;

    public RoundedCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
        Margin = new(0);
    }

    public void ApplyTheme()
    {
        BackColor = UseAltSurface ? UiTheme.SurfaceAlt : UiTheme.Surface;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Background);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float radius = CornerRadius * scale;
        using (var fill = new SolidBrush(UseAltSurface ? UiTheme.SurfaceAlt : UiTheme.Surface))
            UiGraphics.FillRoundRect(g, fill, rect, radius);
        if (ShowBorder)
        {
            using var border = new Pen(UiTheme.Line, 1f);
            UiGraphics.DrawRoundRect(g, border, rect, radius);
        }
    }
}

internal sealed class SegmentedControl : Control, IThemeable
{
    private string[] labels = [];
    private int[] badges = [];
    private int selectedIndex;
    private int hoverIndex = -1;
    private Rectangle[] itemRects = [];

    public event EventHandler? SelectedIndexChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            if (value == selectedIndex || value < 0 || value >= labels.Length) return;
            selectedIndex = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public SegmentedControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Font = UiTheme.Font(9f);
        Cursor = Cursors.Hand;
        Height = 34;
        Margin = new(0);
    }

    public void SetItems(string[] items)
    {
        labels = items;
        badges = new int[items.Length];
        selectedIndex = Math.Clamp(selectedIndex, 0, Math.Max(0, items.Length - 1));
        Invalidate();
    }

    public void SetBadge(int index, int count)
    {
        if (index < 0 || index >= badges.Length || badges[index] == count) return;
        badges[index] = count;
        Invalidate();
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hit = HitTest(e.Location);
        if (hit != hoverIndex) { hoverIndex = hit; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (Enabled && e.Button == MouseButtons.Left)
        {
            int hit = HitTest(e.Location);
            if (hit >= 0) SelectedIndex = hit;
            Focus();
        }
        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && labels.Length > 0)
        {
            if (e.KeyCode == Keys.Left && selectedIndex > 0) { SelectedIndex--; e.Handled = true; }
            else if (e.KeyCode == Keys.Right && selectedIndex < labels.Length - 1) { SelectedIndex++; e.Handled = true; }
        }
        base.OnKeyDown(e);
    }

    private int HitTest(Point pt)
    {
        for (int i = 0; i < itemRects.Length; i++)
            if (itemRects[i].Contains(pt)) return i;
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Background);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var outer = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using (var trackBrush = new SolidBrush(p.SurfaceAlt)) UiGraphics.FillRoundRect(g, trackBrush, outer, 9f * scale);
        using (var trackBorder = new Pen(p.Line, 1f)) UiGraphics.DrawRoundRect(g, trackBorder, outer, 9f * scale);

        if (labels.Length == 0) return;

        int pad = (int)Math.Round(3 * scale);
        int innerW = Width - pad * 2;
        int innerH = Height - pad * 2;
        itemRects = new Rectangle[labels.Length];

        // Distribute width proportionally to text + badge width.
        int[] natural = new int[labels.Length];
        int totalNatural = 0;
        using var boldFont = UiTheme.Font(9f, FontStyle.Bold);
        using var badgeFont = UiTheme.Font(7.5f, FontStyle.Bold);
        for (int i = 0; i < labels.Length; i++)
        {
            int tw = TextRenderer.MeasureText(g, labels[i], boldFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            int bw = badges[i] > 0 ? (int)Math.Round(22 * scale) : 0;
            natural[i] = tw + bw + (int)Math.Round(20 * scale);
            totalNatural += natural[i];
        }

        int x = pad;
        for (int i = 0; i < labels.Length; i++)
        {
            int w = i == labels.Length - 1 ? (pad + innerW - x) : (int)Math.Round(innerW * (natural[i] / (double)Math.Max(1, totalNatural)));
            itemRects[i] = new Rectangle(x, pad, Math.Max(20, w), innerH);
            x += w;

            bool active = i == selectedIndex;
            bool hover = i == hoverIndex && Enabled;
            var segRect = new RectangleF(itemRects[i].X + 0.5f, itemRects[i].Y + 0.5f, itemRects[i].Width - 1f, itemRects[i].Height - 1f);

            if (active)
            {
                using var fill = new SolidBrush(p.Surface);
                UiGraphics.FillRoundRect(g, fill, segRect, 7f * scale);
                using var border = new Pen(p.LineStrong, 1f);
                UiGraphics.DrawRoundRect(g, border, segRect, 7f * scale);
            }
            else if (hover)
            {
                using var fill = new SolidBrush(p.Hover);
                UiGraphics.FillRoundRect(g, fill, segRect, 7f * scale);
            }

            Color textColor = !Enabled ? p.Muted : active ? p.Ink : p.Muted;
            var font = active ? boldFont : Font;
            bool hasBadge = badges[i] > 0;
            int textW = TextRenderer.MeasureText(g, labels[i], font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            string badgeText = badges[i] > 99 ? "99+" : badges[i].ToString();
            int badgeW = hasBadge ? Math.Max((int)Math.Round(18 * scale), TextRenderer.MeasureText(g, badgeText, badgeFont, Size.Empty, TextFormatFlags.NoPadding).Width + (int)Math.Round(8 * scale)) : 0;
            int badgeH = (int)Math.Round(16 * scale);
            int gap = hasBadge ? (int)Math.Round(5 * scale) : 0;
            int contentW = textW + gap + badgeW;
            int startX = itemRects[i].X + Math.Max(4, (itemRects[i].Width - contentW) / 2);

            TextRenderer.DrawText(g, labels[i], font, new Rectangle(startX, itemRects[i].Y, textW + 2, itemRects[i].Height), textColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            if (hasBadge)
            {
                var bRect = new RectangleF(startX + textW + gap, itemRects[i].Y + (itemRects[i].Height - badgeH) / 2f, badgeW, badgeH);
                using var bFill = new SolidBrush(i == 2 ? p.AmberBack : p.AccentSoft);
                UiGraphics.FillRoundRect(g, bFill, bRect, badgeH / 2f);
                TextRenderer.DrawText(g, badgeText, badgeFont, Rectangle.Round(bRect), i == 2 ? p.Amber : p.AccentText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}

internal sealed class StyledTextBox : Control, IThemeable
{
    private readonly TextBox inner = new() { BorderStyle = BorderStyle.None };
    private bool showSearch;
    private bool clearHovered;
    private Rectangle clearRect;

    public new event EventHandler? TextChanged;
    public event EventHandler? Cleared;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => inner.Text;
        set { inner.Text = value ?? ""; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string PlaceholderText
    {
        get => inner.PlaceholderText;
        set => inner.PlaceholderText = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowSearchIcon
    {
        get => showSearch;
        set { showSearch = value; LayoutInner(); Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowClearButton { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public new string? AccessibleName
    {
        get => inner.AccessibleName;
        set { base.AccessibleName = value; inner.AccessibleName = value; }
    }

    public TextBox InnerTextBox => inner;

    public StyledTextBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 36;
        Margin = new(0);
        Font = UiTheme.Font(9.5f);
        inner.Font = Font;
        inner.TextChanged += (_, e) => { LayoutInner(); Invalidate(); TextChanged?.Invoke(this, e); };
        inner.GotFocus += (_, _) => Invalidate();
        inner.LostFocus += (_, _) => Invalidate();
        inner.KeyDown += (_, e) =>
        {
            if (ShowClearButton && e.KeyCode == Keys.Escape && inner.TextLength > 0)
            {
                inner.Clear();
                Cleared?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        Controls.Add(inner);
        ApplyTheme();
    }

    public void FocusInput(bool selectAll = false)
    {
        inner.Focus();
        if (selectAll) inner.SelectAll();
    }

    public void Clear() => inner.Clear();

    public void ApplyTheme()
    {
        inner.BackColor = UiTheme.SurfaceAlt;
        inner.ForeColor = UiTheme.Ink;
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        inner.Font = Font;
        LayoutInner();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutInner();
    }

    private void LayoutInner()
    {
        float scale = DeviceDpi / 96f;
        int left = (int)Math.Round((showSearch ? 32 : 12) * scale);
        bool hasClear = ShowClearButton && inner.TextLength > 0;
        int right = (int)Math.Round((hasClear ? 30 : 12) * scale);
        int textH = inner.PreferredHeight;
        int top = Math.Max(4, (Height - textH) / 2);
        inner.Bounds = new Rectangle(left, top, Math.Max(20, Width - left - right), textH);
        int clearSize = (int)Math.Round(22 * scale);
        clearRect = hasClear ? new Rectangle(Width - clearSize - (int)Math.Round(5 * scale), (Height - clearSize) / 2, clearSize, clearSize) : Rectangle.Empty;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool over = !clearRect.IsEmpty && clearRect.Contains(e.Location);
        if (over != clearHovered) { clearHovered = over; Invalidate(); }
        Cursor = over ? Cursors.Hand : Cursors.IBeam;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (clearHovered) { clearHovered = false; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && !clearRect.IsEmpty && clearRect.Contains(e.Location))
        {
            inner.Clear();
            inner.Focus();
            Cleared?.Invoke(this, EventArgs.Empty);
            return;
        }
        inner.Focus();
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Background);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float radius = 8f * scale;
        using (var fill = new SolidBrush(p.SurfaceAlt)) UiGraphics.FillRoundRect(g, fill, rect, radius);
        using (var border = new Pen(inner.Focused ? p.AccentText : p.LineStrong, inner.Focused ? 1.5f : 1f))
            UiGraphics.DrawRoundRect(g, border, rect, radius);

        if (showSearch)
        {
            int iconSize = (int)Math.Round(14 * scale);
            var iconRect = new RectangleF(10 * scale, (Height - iconSize) / 2f, iconSize, iconSize);
            UiGraphics.DrawIcon(g, UiIcon.Search, iconRect, inner.Focused ? p.AccentText : p.Muted, scale);
        }

        if (!clearRect.IsEmpty)
        {
            if (clearHovered)
            {
                using var hoverBrush = new SolidBrush(p.Hover);
                g.FillEllipse(hoverBrush, clearRect);
            }
            float inset = 5f * scale;
            UiGraphics.DrawIcon(g, UiIcon.Close, RectangleF.Inflate(clearRect, -inset, -inset), clearHovered ? p.Ink : p.Muted, scale);
        }
    }
}

internal sealed class StatusPill : Control, IThemeable
{
    private string status = "未選択";
    private bool showDot = true;
    private bool neutralChip;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string StatusText
    {
        get => status;
        set { status = value; ResizeToContent(); Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowDot
    {
        get => showDot;
        set { showDot = value; ResizeToContent(); Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool NeutralChip
    {
        get => neutralChip;
        set { neutralChip = value; ResizeToContent(); Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<(Color Fore, Color Back, Color Dot)>? CustomColors { get; set; }

    public StatusPill()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = UiTheme.Font(8.5f, FontStyle.Bold);
        TabStop = false;
        Margin = new(0);
        Height = 24;
    }

    public void ApplyTheme() => Invalidate();

    public void ResizeToContent()
    {
        float scale = DeviceDpi / 96f;
        var textSize = TextRenderer.MeasureText(status, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        int dotSpace = showDot ? (int)Math.Round(12 * scale) : 0;
        int minW = showDot ? (int)Math.Round(44 * scale) : (int)Math.Round(24 * scale);
        int pad = showDot ? (int)Math.Round(18 * scale) : (int)Math.Round(16 * scale);
        Width = Math.Max(minW, textSize.Width + dotSpace + pad);
        Height = Math.Max((int)Math.Round(22 * scale), textSize.Height + (int)Math.Round(7 * scale));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;

        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Surface);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var (fore, back, dot) = CustomColors is not null
            ? CustomColors()
            : neutralChip
                ? (UiTheme.Muted, UiTheme.SurfaceAlt, UiTheme.Muted)
                : UiTheme.StatusColors(status);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using (var fill = new SolidBrush(back)) UiGraphics.FillRoundRect(g, fill, rect, rect.Height / 2f);

        if (!showDot)
        {
            TextRenderer.DrawText(g, status, Font, ClientRectangle, fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return;
        }

        int padX = (int)Math.Round(9 * scale);
        int x = padX;
        float d = 6f * scale;
        using (var dotBrush = new SolidBrush(dot)) g.FillEllipse(dotBrush, x, (Height - d) / 2f, d, d);
        x += (int)Math.Round(d + 6 * scale);
        var textRect = new Rectangle(x, 0, Math.Max(4, Width - x - padX + 2), Height);
        TextRenderer.DrawText(g, status, Font, textRect, fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

internal sealed class CalloutBanner : Control, IThemeable
{
    private string message = "";
    private string tone = "neutral";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Message
    {
        get => message;
        set { message = value; UpdateHeight(); Invalidate(); }
    }

    // "neutral", "amber", "red", "accent", "green"
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Tone
    {
        get => tone;
        set { tone = value; Invalidate(); }
    }

    public CalloutBanner()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = UiTheme.Font(9.2f);
        TabStop = false;
        Margin = new(0);
        Height = 44;
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateHeight();
    }

    private void UpdateHeight()
    {
        float scale = DeviceDpi / 96f;
        int padX = (int)Math.Round(16 * scale);
        int padY = (int)Math.Round(10 * scale);
        int available = Math.Max(120, Width - padX * 2 - (int)Math.Round(4 * scale));
        var measured = TextRenderer.MeasureText(string.IsNullOrEmpty(message) ? " " : message, Font, new Size(available, 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        int minH = (int)Math.Round(40 * scale);
        int maxH = (int)Math.Round(76 * scale);
        Height = Math.Clamp(measured.Height + padY * 2, minH, maxH);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Surface);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var (back, fore, bar) = tone switch
        {
            "amber" => (p.AmberBack, p.Amber, p.Amber),
            "red" => (p.RedBack, p.Red, p.Red),
            "accent" => (p.AccentSoft, p.AccentText, p.AccentText),
            "green" => (p.GreenBack, p.Green, p.Green),
            _ => (p.SurfaceAlt, p.Muted, p.LineStrong)
        };

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float radius = 9f * scale;
        using (var fill = new SolidBrush(back)) UiGraphics.FillRoundRect(g, fill, rect, radius);

        float barW = 3.5f * scale;
        float barInset = 8f * scale;
        var barRect = new RectangleF(6f * scale, barInset, barW, Math.Max(8f, Height - barInset * 2f));
        using (var barBrush = new SolidBrush(bar)) UiGraphics.FillRoundRect(g, barBrush, barRect, barW / 2f);

        int left = (int)Math.Round(18 * scale);
        int right = (int)Math.Round(12 * scale);
        int top = (int)Math.Round(8 * scale);
        var textRect = new Rectangle(left, top, Math.Max(20, Width - left - right), Math.Max(16, Height - top * 2));
        TextRenderer.DrawText(g, message, Font, textRect, fore,
            TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

internal sealed class StatTile : Control, IThemeable
{
    private string caption = "";
    private string value = "—";
    private bool emphasize;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Caption { get => caption; set { caption = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Value { get => value; set { this.value = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Emphasize { get => emphasize; set { emphasize = value; Invalidate(); } }

    public StatTile()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 62;
        Margin = new(0);
        TabStop = false;
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Surface);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using (var fill = new SolidBrush(p.SurfaceAlt)) UiGraphics.FillRoundRect(g, fill, rect, 10f * scale);
        using (var border = new Pen(p.Line, 1f)) UiGraphics.DrawRoundRect(g, border, rect, 10f * scale);

        int padX = (int)Math.Round(10 * scale);
        int padTop = (int)Math.Round(9 * scale);
        using var captionFont = UiTheme.Font(8.2f);
        using var valueFont = UiTheme.Font(emphasize ? 11.2f : 10f, FontStyle.Bold);

        var capRect = new Rectangle(padX, padTop, Math.Max(10, Width - padX * 2), (int)Math.Round(16 * scale));
        TextRenderer.DrawText(g, caption, captionFont, capRect, p.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

        var valRect = new Rectangle(padX, capRect.Bottom + (int)Math.Round(3 * scale), Math.Max(10, Width - padX * 2), Math.Max(16, Height - capRect.Bottom - (int)Math.Round(8 * scale)));
        TextRenderer.DrawText(g, value, valueFont, valRect, p.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

internal sealed class PathRowControl : Control, IThemeable
{
    private string pathText = "";
    private bool hovered;
    private bool clickable;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string PathText { get => pathText; set { pathText = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Clickable
    {
        get => clickable;
        set { clickable = value; Cursor = value ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    public PathRowControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = UiTheme.Font(8.8f);
        Height = 32;
        Margin = new(0);
        TabStop = false;
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnMouseEnter(EventArgs e) { if (clickable) { hovered = true; Invalidate(); } base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { if (hovered) { hovered = false; Invalidate(); } base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Surface);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using (var fill = new SolidBrush(hovered ? p.Hover : p.SurfaceAlt)) UiGraphics.FillRoundRect(g, fill, rect, 8f * scale);
        using (var border = new Pen(hovered ? p.LineStrong : p.Line, 1f)) UiGraphics.DrawRoundRect(g, border, rect, 8f * scale);

        int padX = (int)Math.Round(10 * scale);
        int iconSize = (int)Math.Round(14 * scale);
        int left = padX;
        if (clickable)
        {
            UiGraphics.DrawIcon(g, UiIcon.Folder, new RectangleF(padX, (Height - iconSize) / 2f, iconSize, iconSize), hovered ? p.AccentText : p.Muted, scale);
            left += iconSize + (int)Math.Round(8 * scale);
        }

        int rightActionW = clickable ? (int)Math.Round(38 * scale) : 0;
        var textRect = new Rectangle(left, 0, Math.Max(20, Width - left - rightActionW - padX), Height);
        TextRenderer.DrawText(g, pathText, Font, textRect, clickable ? p.Ink : p.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        if (clickable)
        {
            using var actionFont = UiTheme.Font(8.5f, FontStyle.Bold);
            var actionRect = new Rectangle(Width - rightActionW - padX, 0, rightActionW, Height);
            TextRenderer.DrawText(g, "開く", actionFont, actionRect, hovered ? p.AccentText : p.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}

internal sealed class SmoothProgressBar : Control, IThemeable
{
    private readonly System.Windows.Forms.Timer anim = new() { Interval = 16 };
    private float phase;
    private bool active;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Active
    {
        get => active;
        set
        {
            if (active == value) return;
            active = value;
            Visible = value;
            if (value) { phase = 0f; anim.Start(); }
            else anim.Stop();
            Invalidate();
        }
    }

    public SmoothProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 3;
        Visible = false;
        TabStop = false;
        anim.Tick += (_, _) =>
        {
            phase = (phase + 0.018f) % 1.4f;
            Invalidate();
        };
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = UiTheme.Current;
        using var track = new SolidBrush(p.Line);
        e.Graphics.FillRectangle(track, ClientRectangle);
        if (!active || Width <= 0) return;
        float barW = Width * 0.32f;
        float x = (phase - 0.32f) * Width;
        using var bar = new SolidBrush(p.AccentText);
        e.Graphics.FillRectangle(bar, x, 0, barW, Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) anim.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class LibraryGrid : DataGridView
{
    public LibraryGrid() => DoubleBuffered = true;
}

internal sealed class GameGlyph : Control, IThemeable
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Image? GameImage { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string GameName { get; set; } = "T";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool FullBleedImage { get; set; }

    public GameGlyph()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new(64, 64);
        TabStop = false;
        Margin = new(0);
    }

    public void ApplyTheme() => Invalidate();

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f;
        var p = UiTheme.Current;

        Color parentBack = UiGraphics.OpaqueBackColor(this, UiTheme.Surface);
        using (var bg = new SolidBrush(parentBack)) g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float radius = 14f * scale;

        if (GameImage is { } img && FullBleedImage)
        {
            g.DrawImage(img, new Rectangle(2, 2, Width - 4, Height - 4));
            return;
        }

        using (var brush = new SolidBrush(p.AccentSoft)) UiGraphics.FillRoundRect(g, brush, rect, radius);
        using (var border = new Pen(p.Line, 1f)) UiGraphics.DrawRoundRect(g, border, rect, radius);

        if (GameImage is { } iconImg)
        {
            int inset = Math.Max(8, Width / 6);
            g.DrawImage(iconImg, new Rectangle(inset, inset, Width - inset * 2, Height - inset * 2));
        }
        else
        {
            using var font = UiTheme.Font(22, FontStyle.Bold);
            string initial = string.IsNullOrWhiteSpace(GameName) ? "T" : System.Globalization.StringInfo.GetNextTextElement(GameName);
            TextRenderer.DrawText(g, initial, font, ClientRectangle, p.AccentText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
