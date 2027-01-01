using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace VNsave.App;

public enum Tone { Plain, Accent, Warn, Bad }

// A game in the list.
public sealed class RowView(GameEntry entry, GameIcon? icon, bool canStart) : INotifyPropertyChanged
{
    private readonly Accent accent = IconColor.For(icon?.Color, Theme.Current.IsDark, Theme.Current.Ink, Theme.Current.Page);
    private double opacity = 1;
    public event PropertyChangedEventHandler? PropertyChanged;
    public GameEntry Entry => entry;
    public string Initial => icon is null ? StringInfo.GetNextTextElement(entry.Title) : "";
    public Brush? Picture { get; } = Cover(icon);
    public string Note => entry.Notice ?? (entry.Play is { } play ? PlayTimeLog.Format(play.Total) + "・" + Words.Day(play.LastPlayedUtc)
        : entry.Local?.LastSyncUtc is { } synced ? Words.Day(synced) + "に同期" : "まだ遊んでいません");
    public Tone Tone => entry.State switch
    {
        GameState.Unsent => Tone.Warn, GameState.Missing or GameState.Failed => Tone.Bad, GameState.Incoming or GameState.Running => Tone.Accent, _ => Tone.Plain
    };
    public bool CanStart => canStart;
    public string StartText => entry.HasSave ? "続きから" : "はじめから";
    public string StartName => entry.Title + " を" + StartText;
    public string SpokenName => entry.Title + "、" + Note;
    public Brush AccentText => Theme.Brush(accent.Text);
    public Brush Button => Theme.Brush(accent.Button);
    public Brush ButtonText => Theme.Brush(accent.ButtonText);
    public double Opacity
    {
        get => opacity;
        set { if (opacity == value) return; opacity = value; PropertyChanged?.Invoke(this, new(nameof(Opacity))); }
    }

    public static Brush? Cover(GameIcon? icon)
    {
        if (icon is null) return null;
        var brush = new ImageBrush(icon.Image) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }
}

// A line of the save record.
public sealed record LineView(RecordRow Row, string Stamp, GridLength StampWidth, double BarWidth, bool IsNew, bool Brief)
{
    public string Note => Row.Mark switch
    {
        RowMark.Here => Brief ? "いまのセーブ" : "いまこの PC にあるセーブ", RowMark.Unsent => Brief ? "未送信" : "この PC にあり、未送信", RowMark.Changed => "未送信",
        RowMark.Incoming => Brief ? "新しいセーブ" : "始めると取り込みます", _ => ""
    };
    public string Hint => Row.At.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture) + Row.Place switch
    {
        Place.ThisPc => "　この PC", Place.OtherPc => "　もう 1 台の PC", _ => "　遊んだ記録だけが残っています"
    };

    // In a narrow window the bars go first, then the longer notes.
    public static LineView[] From(IReadOnlyList<RecordRow> rows, DateTimeOffset now, bool firstIsNew, double windowWidth)
    {
        bool years = rows.Any(r => Words.NeedsYear(r.At, now));
        double longest = Math.Max(rows.Max(r => r.Played?.TotalMinutes) ?? 0, 60);
        return rows.Select((row, i) => new LineView(row, Words.Stamp(row.At, now), new(years ? 172 : 140),
            windowWidth >= 1180 && row.Played is { } played ? Math.Max(3, played.TotalMinutes / longest * 120) : 0, firstIsNew && i == 0, windowWidth < 1060)).ToArray();
    }
}

public static class Words
{
    private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");
    // The year is left out while the month alone cannot be mistaken for another year's.
    public static bool NeedsYear(DateTimeOffset at, DateTimeOffset now) => (now - at).TotalDays > 330;
    public static string Stamp(DateTimeOffset at, DateTimeOffset now) => at.ToLocalTime().ToString(NeedsYear(at, now) ? "yyyy/M/dd（ddd）HH:mm" : "M/dd（ddd）HH:mm", Japanese);
    public static string Day(DateTimeOffset at) => at.ToLocalTime().ToString(NeedsYear(at, DateTimeOffset.Now) ? "yyyy年M月d日" : "M月d日", Japanese);
}

// The two lanes beside the record: a dot for every save, and the line that shows where the play went on.
public sealed class LaneGraph : FrameworkElement
{
    public const double RowHeight = 34, ThisPcX = 30, OtherPcX = 96;
    private IReadOnlyList<RecordRow> rows = [];

    public void Show(IReadOnlyList<RecordRow> value) { rows = value; InvalidateMeasure(); InvalidateVisual(); }
    protected override Size MeasureOverride(Size available) => new(134, rows.Count * RowHeight);

    protected override void OnRender(DrawingContext dc)
    {
        static double Y(int row) => row * RowHeight + RowHeight / 2;
        static double X(RecordRow row) => row.Place == Place.OtherPc ? OtherPcX : ThisPcX;
        Brush faint = Find("Faint"), page = Find("Page");
        var solid = new Pen(faint, 1.5);
        var dashed = new Pen(faint, 1.5) { DashStyle = new([2, 2.6], 0), DashCap = PenLineCap.Flat };

        // Lines without a save have no place, so the line passes them by.
        var saves = Enumerable.Range(0, rows.Count).Where(i => rows[i].Place != Place.Unknown).ToArray();
        for (int i = 0; i + 1 < saves.Length; i++)
        {
            int upper = saves[i], lower = saves[i + 1];
            double x1 = X(rows[upper]), x2 = X(rows[lower]);
            var path = new StreamGeometry();
            using (var draw = path.Open())
            {
                draw.BeginFigure(new(x1, Y(upper)), false, false);
                if (lower - upper > 1) draw.LineTo(new(x1, Y(lower - 1)), true, false);
                if (x1 == x2) draw.LineTo(new(x2, Y(lower)), true, false);
                else draw.BezierTo(new(x1, Y(lower - 1) + 20), new(x2, Y(lower) - 20), new(x2, Y(lower)), true, false);
            }
            dc.DrawGeometry(null, rows[upper].LocalOnly ? dashed : solid, path);
        }
        foreach (int i in saves)
            dc.DrawEllipse(rows[i].LocalOnly ? page : Find(rows[i].Place == Place.OtherPc ? "Muted" : "On"), new Pen(rows[i].LocalOnly ? Find("Warn") : page, 2),
                new(X(rows[i]), Y(i)), 5, 5);
    }

    private Brush Find(string key) => (Brush)FindResource(key);
}
