namespace VNsave.App.Tests;

public sealed class SaveRecordTests
{
    private const string Game = "0123456789abcdef0123456789abcdef", Mine = "me", Other = "other";
    private static readonly DateTimeOffset Day = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static SnapshotComplete Save(string id, double hours, string device = Mine, string? basis = "x") => new(id, Game, Day.AddHours(hours), basis, "hash-" + id, device);
    // A session that ended the given time before the save at that hour.
    private static string Session(double endHours, int minutes, int secondsBefore = 8)
    {
        var start = Day.AddHours(endHours).AddSeconds(-secondsBefore).AddMinutes(-minutes);
        return start.UtcDateTime.ToString("yyyyMMdd't'HHmmss'z'") + "-0a1b2c3d-" + minutes * 60 + ".json";
    }

    [Fact]
    public void ASaveTakesTheSessionThatEndedJustBeforeIt()
    {
        var rows = SaveRecord.Build(new(Mine) { Published = [Save("a", 0, basis: null), Save("b", 3)], Sessions = [Session(3, 72)], CurrentId = "b" });
        Assert.Equal(["1時間12分遊んで保存", "最初に送ったセーブ"], rows.Select(r => r.Text));
        Assert.Equal(TimeSpan.FromMinutes(72), rows[0].Played);
        Assert.Equal(RowMark.Here, rows[0].Mark);
        Assert.Equal(RowMark.None, rows[1].Mark);
    }

    [Fact]
    public void ASessionIsUsedForOneSaveOnly()
    {
        // Uploaded by hand right after the automatic save of the same session.
        var rows = SaveRecord.Build(new(Mine) { Published = [Save("a", 3), Save("b", 3.02)], Sessions = [Session(3, 30)] });
        Assert.Equal(["セーブを送信", "30分遊んで保存"], rows.Select(r => r.Text));
    }

    [Fact]
    public void ASessionWithoutASaveIsListedWithoutSayingWhichPc()
    {
        var row = Assert.Single(SaveRecord.Build(new(Mine) { Sessions = [Session(5, 23), Session(5, 23), "broken.json"] }));
        Assert.Equal(("23分遊んだ", Place.Unknown), (row.Text, row.Place));
    }

    [Fact]
    public void AShortSessionIsNotGivenToTheSaveSentJustBeforeIt()
    {
        // The game was started right after that save went out, and ended a second later.
        var rows = SaveRecord.Build(new(Mine) { Published = [Save("a", 3, basis: null), Save("b", 3.0015)], Sessions = [Day.AddHours(3).UtcDateTime.ToString("yyyyMMdd't'HHmmss'z'") + "-0a1b2c3d-1.json"] });
        Assert.Equal(["1分未満遊んで保存", "最初に送ったセーブ"], rows.Select(r => r.Text));
    }

    [Theory]
    [InlineData(200)]   // Ended too long before the save.
    [InlineData(-60)]   // Still running when the save was made, on the other PC.
    public void ASessionThatDoesNotFitTheSaveStaysApart(int secondsBefore) =>
        Assert.Equal(2, SaveRecord.Build(new(Mine) { Published = [Save("a", 3)], Sessions = [Session(3, 30, secondsBefore)] }).Count);

    [Fact]
    public void TheNewestGenerationOfTheOtherPcIsMarkedAsIncoming()
    {
        var rows = SaveRecord.Build(new(Mine) { Published = [Save("a", 0), Save("b", 5, Other)], CurrentId = "a", Incoming = true });
        Assert.Equal([(Place.OtherPc, RowMark.Incoming), (Place.ThisPc, RowMark.Here)], rows.Select(r => (r.Place, r.Mark)));
    }

    [Fact]
    public void AnUnsentSaveReplacesTheMarkOfTheLastSyncedOne()
    {
        var rows = SaveRecord.Build(new(Mine) { Published = [Save("a", 0)], Pending = [Save("b", 4)], Sessions = [Session(4, 50)], CurrentId = "a", ChangedUtc = Day.AddHours(4) });
        Assert.Equal([("50分遊んで保存", RowMark.Unsent), ("セーブを送信", RowMark.None)], rows.Select(r => (r.Text, r.Mark)));
        Assert.True(rows[0].LocalOnly);
    }

    [Fact]
    public void SavesChangedOutsideTsuzuriGetTheirOwnRow()
    {
        var rows = SaveRecord.Build(new(Mine) { Published = [Save("a", 0)], CurrentId = "a", ChangedUtc = Day.AddHours(9) });
        Assert.Equal([RowMark.Changed, RowMark.None], rows.Select(r => r.Mark));
        Assert.Equal(Day.AddHours(9), rows[0].At);
    }
}

public sealed class IconColorTests
{
    private static byte[] Pixels(params (byte R, byte G, byte B, int Count)[] parts) =>
        parts.SelectMany(p => Enumerable.Repeat(new[] { p.B, p.G, p.R, (byte)255 }, p.Count)).SelectMany(p => p).ToArray();

    [Theory]
    [InlineData(0, 0, 0)] [InlineData(255, 255, 255)] [InlineData(200, 30, 90)] [InlineData(12, 140, 200)] [InlineData(240, 210, 60)]
    public void AColourSurvivesTheRoundTrip(byte r, byte g, byte b)
    {
        var color = Oklch.From(r, g, b).ToColor();
        Assert.InRange(Math.Abs(color.R - r) + Math.Abs(color.G - g) + Math.Abs(color.B - b), 0, 4);
    }

    [Fact]
    public void TheHueWithTheMostColourWins() =>
        Assert.InRange(IconColor.Of(Pixels((255, 255, 255, 900), (20, 90, 220, 700), (210, 40, 40, 200))).H, 240, 290);

    [Fact]
    public void AnIconWithoutColourStaysNeutral()
    {
        Assert.InRange(IconColor.Of(Pixels((90, 90, 90, 1000))).C, 0, .02);
        Assert.True(IconColor.Of(Pixels((255, 255, 255, 900), (200, 0, 0, 100))).L > .9);
        Assert.InRange(IconColor.Of(new byte[400]).C, 0, .02);
    }

    // Whatever the icon is, the button text and the marks on the page stay readable.
    [Fact]
    public void EveryHueIsReadableInBothThemes()
    {
        var themes = new[] { (Dark: true, Ink: Theme.Dark.Ink, Page: Theme.Dark.Page), (Dark: false, Ink: Theme.Light.Ink, Page: Theme.Light.Page) };
        foreach (var theme in themes)
            foreach (var color in from l in new[] { .36, .44, .52, .8, .88 } from c in new[] { .06, .1, .14 } from h in Enumerable.Range(0, 24) select new Oklch(l, c, h * 15))
            {
                var accent = IconColor.For(color, theme.Dark, theme.Ink, theme.Page);
                Assert.True(Contrast(accent.Button, accent.ButtonText) >= 4.5, $"button {color} {Contrast(accent.Button, accent.ButtonText):0.0}");
                Assert.True(Contrast(accent.Text, theme.Page) >= 4.5, $"text {color} {Contrast(accent.Text, theme.Page):0.0}");
            }
    }

    private static double Contrast(System.Windows.Media.Color a, System.Windows.Media.Color b)
    {
        static double Luminance(System.Windows.Media.Color c)
        {
            static double Lin(byte v) { double x = v / 255d; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }
            return .2126 * Lin(c.R) + .7152 * Lin(c.G) + .0722 * Lin(c.B);
        }
        double first = Luminance(a), second = Luminance(b);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }
}
