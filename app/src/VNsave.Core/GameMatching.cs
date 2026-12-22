using System.Text;

namespace VNsave.Core;

public enum GameMatch { Different, Unsure, Same }

// Engines ship the same executable with every title ("SiglusEngine.exe" / "Siglus", "Game.exe" without a product name),
// so equal executable and product names only make two games candidates. The title decides; when it differs, the user does.
public static class GameMatching
{
    public static GameMatch Compare(CloudGame game, GameIdentity identity)
    {
        if (!game.ExecutableName.Equals(Path.GetFileName(identity.ExecutablePath), StringComparison.OrdinalIgnoreCase) ||
            !game.ProductName.Equals(identity.ProductName, StringComparison.OrdinalIgnoreCase)) return GameMatch.Different;
        return SameTitle(game.DisplayName, identity.DisplayName) ? GameMatch.Same : GameMatch.Unsure;
    }

    // The game on this PC that already covers this executable: the same file, or another copy of the same title.
    public static LocalGame? Registered(IEnumerable<LocalGame> local, GameIdentity identity) => local.FirstOrDefault(g =>
        Path.GetFullPath(g.ExecutablePath).Equals(Path.GetFullPath(identity.ExecutablePath), StringComparison.OrdinalIgnoreCase) ||
        Compare(g.Definition, identity) == GameMatch.Same);

    // Games on this PC with the same executable and product name under another title: another title of the same engine,
    // or this very game after its title was edited and its folder moved. Only the user can tell.
    public static LocalGame[] PossiblyRegistered(IEnumerable<LocalGame> local, GameIdentity identity) =>
        local.Where(g => Compare(g.Definition, identity) == GameMatch.Unsure).ToArray();

    // Shared games not set up on this PC yet that the executable may belong to. Equal titles come alone, so a title
    // that matches is never mixed with others that merely use the same engine.
    public static (CloudGame[] Games, bool Certain) Shared(IEnumerable<CloudGame> cloud, IEnumerable<LocalGame> local, GameIdentity identity)
    {
        var known = local.Select(g => g.Definition.GameId).ToHashSet(StringComparer.Ordinal);
        var candidates = cloud.Where(g => !known.Contains(g.GameId)).Select(g => (Game: g, Match: Compare(g, identity)))
            .Where(c => c.Match != GameMatch.Different).ToArray();
        var same = candidates.Where(c => c.Match == GameMatch.Same).Select(c => c.Game).ToArray();
        return same.Length > 0 ? (same, same.Length == 1) : (candidates.Select(c => c.Game).ToArray(), false);
    }

    // Symbols count: "Rewrite" and "Rewrite+" are two games. A name that only says the engine or "Game" proves nothing.
    private static bool SameTitle(string first, string second) =>
        GameDetector.IsTitle(first) && Fold(first).Equals(Fold(second), StringComparison.OrdinalIgnoreCase);
    private static string Fold(string title) => title.Normalize(NormalizationForm.FormKC).Trim();
}
