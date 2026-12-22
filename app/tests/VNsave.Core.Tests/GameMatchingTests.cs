namespace VNsave.Core.Tests;

public sealed class GameMatchingTests
{
    private static int next;
    private static CloudGame Cloud(string title, string exe = "SiglusEngine.exe", string product = "Siglus") =>
        new((++next).ToString("x32", System.Globalization.CultureInfo.InvariantCulture), title, exe, product, "SiglusEngine", [new("save1", "Documents", "Key/" + next)]);
    private static GameIdentity Selected(string title, string exe = @"D:\games\new\SiglusEngine.exe", string product = "Siglus") => new(exe, title, product, "");
    private static LocalGame Local(CloudGame game, string exe) => new() { Definition = game, ExecutablePath = exe, Locations = [new("save1", @"D:\saves\" + game.GameId)] };

    [Theory]
    [InlineData("anemoi", "anemoi", GameMatch.Same)]
    [InlineData("anemoi", "Summer Pockets", GameMatch.Unsure)]
    [InlineData("Rewrite", "Rewrite+", GameMatch.Unsure)] // Symbols tell titles apart.
    [InlineData("Novel!!", "novel！！", GameMatch.Same)] // Width and case do not.
    [InlineData("Game", "Game", GameMatch.Unsure)] // A generic name proves nothing, even when equal.
    [InlineData("SiglusEngine", "SiglusEngine", GameMatch.Unsure)]
    public void TheTitleDecidesBetweenGamesThatShareAnEngine(string registered, string selected, GameMatch expected) =>
        Assert.Equal(expected, GameMatching.Compare(Cloud(registered), Selected(selected)));

    [Fact]
    public void AnotherExecutableOrProductIsAnotherGame()
    {
        Assert.Equal(GameMatch.Different, GameMatching.Compare(Cloud("anemoi", exe: "other.exe"), Selected("anemoi")));
        Assert.Equal(GameMatch.Different, GameMatching.Compare(Cloud("anemoi", product: "Other"), Selected("anemoi")));
    }

    [Fact]
    public void ASecondGameOfTheSameEngineCanBeRegistered()
    {
        var anemoi = Local(Cloud("anemoi"), @"D:\key\anemoi\SiglusEngine.exe");
        Assert.Null(GameMatching.Registered([anemoi], Selected("Summer Pockets")));
        Assert.Same(anemoi, GameMatching.Registered([anemoi], Selected("anemoi"))); // Another copy of the same title.
        Assert.Same(anemoi, GameMatching.Registered([anemoi], Selected("Renamed", exe: @"d:\KEY\anemoi\SiglusEngine.exe"))); // The same file.
    }

    [Fact]
    public void ARegisteredGameUnderAnotherTitleIsAskedAbout()
    {
        LocalGame edited = Local(Cloud("My title"), @"D:\old\anemoi\SiglusEngine.exe"), generic = Local(Cloud("Game"), @"D:\old\game\SiglusEngine.exe"),
            other = Local(Cloud("anemoi", product: "Other"), @"D:\old\other\SiglusEngine.exe");
        // Not certain enough to refuse, but not silently another game either.
        Assert.Null(GameMatching.Registered([edited, generic, other], Selected("anemoi")));
        Assert.Equal([edited, generic], GameMatching.PossiblyRegistered([edited, generic, other], Selected("anemoi")));
        Assert.Equal([generic], GameMatching.PossiblyRegistered([generic], Selected("Game"))); // Equal, but the name proves nothing.
        Assert.Empty(GameMatching.PossiblyRegistered([edited], Selected("anemoi", exe: @"D:\new\anemoi.exe")));
    }

    [Fact]
    public void SharedGamesAreLinkedWithoutAskingOnlyForOneEqualTitle()
    {
        CloudGame anemoi = Cloud("anemoi"), pockets = Cloud("Summer Pockets"), rewrite = Cloud("Rewrite");
        // The title wins over the order of the listing.
        var (games, certain) = GameMatching.Shared([anemoi, pockets, rewrite], [], Selected("Summer Pockets"));
        Assert.True(certain); Assert.Equal([pockets], games);
        // No equal title: every candidate is offered, and none is chosen.
        (games, certain) = GameMatching.Shared([anemoi, pockets], [], Selected("Rewrite+"));
        Assert.False(certain); Assert.Equal([anemoi, pockets], games);
        // Two equal titles cannot be told apart.
        (games, certain) = GameMatching.Shared([anemoi, pockets, Cloud("anemoi")], [], Selected("anemoi"));
        Assert.False(certain); Assert.Equal(2, games.Length);
        // A game already set up on this PC is not a candidate.
        (games, certain) = GameMatching.Shared([anemoi], [Local(anemoi, @"D:\key\anemoi\SiglusEngine.exe")], Selected("Summer Pockets"));
        Assert.False(certain); Assert.Empty(games);
    }
}
