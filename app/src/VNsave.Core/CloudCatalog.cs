using System.Text.Json;

namespace VNsave.Core;

// What a start-up already read: game definitions and completion markers never change at a given revision,
// so they are kept on this PC and fetched again only when the listing shows a new revision or content.
internal sealed record CachedMarker(string Path, string Rev, string ContentHash, SnapshotComplete Complete);
internal sealed record CachedGame(string Path, string Rev, string ContentHash, CloudGame Game);
internal sealed record CatalogCache(CachedMarker[] Markers, CachedGame[] Games);

public sealed class CloudCatalog
{
    private readonly DropboxClient client;
    private readonly FolderListingReader reader;
    private readonly CloudIndex index = new();
    private readonly Dictionary<(string, string), CloudGame> gamesCache = [];
    private readonly string? cachePath;
    private CatalogCache? saved;
    private bool cacheRead;
    public IReadOnlyList<CloudGame> Games { get; private set; } = [];
    public IReadOnlyDictionary<string, CompletedSnapshot> Latest { get; private set; } = new Dictionary<string, CompletedSnapshot>();
    public IReadOnlyList<CompletedSnapshot> Completed { get; private set; } = [];
    public IReadOnlyList<(string GameId, string Name)> PlayTimeFiles { get; private set; } = [];
    public IReadOnlyList<(string GameId, string Name)> Backups { get; private set; } = [];
    // Definitions and markers downloaded by this catalog, the start-up cost the cache avoids.
    public int Downloads { get; private set; }
    public CloudCatalog(DropboxClient client, string? cachePath = null)
    {
        this.client = client;
        this.cachePath = cachePath;
        reader = new(client, index, "/vnsave");
    }
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            var batch = reader.Cursor is null ? await reader.ReadAllAsync(ct) : await reader.ContinueAsync(ct);
            if (batch.Rebuilt) gamesCache.Clear();
        }
        catch (DropboxApiException error) when (error.IsNotFound)
        { index.Clear(); Games = []; Completed = []; Latest = new Dictionary<string, CompletedSnapshot>(); PlayTimeFiles = []; Backups = []; return; }
        if (!cacheRead) { cacheRead = true; saved = await ReadCacheAsync(ct); }
        if (saved is not null) index.Seed(saved.Markers.Select(m => (m.Path, m.Rev, m.ContentHash, m.Complete)), "/vnsave");
        int before = Downloads + index.CompletionFetchCount;
        var games = new List<CloudGame>();
        foreach (var entry in index.Entries.Values.Where(e => e.Tag == "file"))
        {
            string[] parts = entry.PathLower.Split('/');
            if (parts.Length != 5 || parts[1] != "vnsave" || parts[2] != "games" || parts[4] != "game.json") continue;
            var key = (entry.PathLower, entry.Rev!);
            if (!gamesCache.TryGetValue(key, out var game) && Saved(entry, parts) is { } known) gamesCache[key] = game = known;
            if (game is null)
            {
                Downloads++;
                var download = await client.DownloadSmallAsync(entry.PathLower, ct, entry.Size);
                using var bytes = new MemoryStream(download.Bytes);
                var fingerprint = await FileHash.ComputeAsync(bytes, ct);
                if (download.Metadata.Rev != entry.Rev || fingerprint.ContentHash != entry.ContentHash || fingerprint.Size != entry.Size) throw new UserError("ゲーム定義が一覧と一致しません。");
                game = JsonSerializer.Deserialize<CloudGame>(download.Bytes, JsonFormat.Options) ?? throw new UserError("ゲーム定義が空です。");
                ValidateGame(game, parts);
                gamesCache[key] = game;
            }
            games.Add(game);
        }
        Games = games;
        Completed = await index.ReadCompletionsAsync(client, "/vnsave", ct);
        Latest = CloudIndex.Latest(Completed);
        PlayTimeFiles = FilesIn("playtime");
        Backups = FilesIn("backups");
        if (Downloads + index.CompletionFetchCount > before) await WriteCacheAsync(ct);
    }
    private static void ValidateGame(CloudGame game, string[] parts)
    {
        LocalRepository.ValidateGameId(game.GameId);
        if (game.GameId != parts[3] || game is { DisplayName: null } or { ExecutableName: null } or { ProductName: null } or { Engine: null } ||
            game.Locations is null or { Length: 0 } || game.Locations.Any(l => l is null or { Id: null } or { Base: null } or { RelativePath: null }) ||
            game.Locations.Select(l => l.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != game.Locations.Length)
            throw new UserError("ゲーム定義が不正です。");
    }
    // A saved definition counts only at the same revision and content as the listing, and is checked like a download.
    private CloudGame? Saved(CloudEntry entry, string[] parts)
    {
        var known = saved?.Games.FirstOrDefault(g => g.Path == entry.PathLower && g.Rev == entry.Rev && g.ContentHash == entry.ContentHash);
        if (known is null) return null;
        try { ValidateGame(known.Game, parts); return known.Game; }
        catch (UserError) { return null; }
    }
    // A missing or unreadable cache only means downloading again.
    private async Task<CatalogCache?> ReadCacheAsync(CancellationToken ct)
    {
        if (cachePath is null || !File.Exists(cachePath)) return null;
        try
        {
            var cache = await JsonFormat.ReadAsync<CatalogCache>(cachePath, ct);
            // Fields missing from a damaged file come back as null.
            return new((cache.Markers ?? []).Where(m => m is { Path: not null, Rev: not null, ContentHash: not null, Complete: not null }).ToArray(),
                (cache.Games ?? []).Where(g => g is { Path: not null, Rev: not null, ContentHash: not null, Game: not null }).ToArray());
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or UserError or NotSupportedException) { return null; }
    }
    private async Task WriteCacheAsync(CancellationToken ct)
    {
        if (cachePath is null) return;
        var games = gamesCache.Where(g => index.Entries.TryGetValue(g.Key.Item1, out var entry) && entry.Rev == g.Key.Item2 && entry.ContentHash is not null)
            .Select(g => new CachedGame(g.Key.Item1, g.Key.Item2, index.Entries[g.Key.Item1].ContentHash!, g.Value)).ToArray();
        var markers = index.KnownCompletions().Select(m => new CachedMarker(m.Path, m.Rev, m.ContentHash, m.Complete)).ToArray();
        saved = new(markers, games);
        try { await JsonFormat.SaveAtomicAsync(cachePath, saved, ct); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    // Files directly in /vnsave/games/<id>/<folder>/.
    private (string GameId, string Name)[] FilesIn(string folder) => index.Entries.Values.Where(e => e.Tag == "file").Select(e => e.PathLower.Split('/'))
        .Where(p => p.Length == 6 && p[1] == "vnsave" && p[2] == "games" && p[4] == folder).Select(p => (p[3], p[5])).ToArray();
    public async Task RegisterAsync(CloudGame game, CancellationToken ct = default)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(game, JsonFormat.Options);
        using var stream = new MemoryStream(bytes);
        var fingerprint = await FileHash.ComputeAsync(stream, ct);
        var metadata = await client.UploadBytesAsync(LocalRepository.RemoteGame(game.GameId) + "/game.json", bytes, ct);
        if (!metadata.Matches(fingerprint)) throw new UserError("ゲーム定義のアップロード結果が一致しません。");
    }
}
