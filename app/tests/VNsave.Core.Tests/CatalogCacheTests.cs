namespace VNsave.Core.Tests;

public sealed class CatalogCacheTests
{
    [Fact]
    public async Task AStartUpReusesSavedDefinitionsAndMarkersAndFetchesOnlyNewOnes()
    {
        using var directory = new TempDirectory(); using var handler = new FakeDropboxHandler(); using var http = new HttpClient(handler);
        var client = new DropboxClient(http, new FakeTokens(), new());
        var (game, service) = await PublishedGame(directory, client);
        string cache = directory.File("cloud-cache.json");
        var first = new CloudCatalog(client, cache); await first.RefreshAsync();
        Assert.True(File.Exists(cache));

        handler.Endpoints.Clear();
        var second = new CloudCatalog(client, cache); await second.RefreshAsync(); // The next start of the app.
        Assert.DoesNotContain(handler.Endpoints, e => e == "files/download" || e == "files/get_metadata");
        Assert.Equal(first.Games.Select(g => g.GameId), second.Games.Select(g => g.GameId));
        Assert.Equal(first.Latest[game.Definition.GameId].SnapshotId, second.Latest[game.Definition.GameId].SnapshotId);

        await File.WriteAllTextAsync(Path.Combine(game.Locations[0].Path, "slot.sav"), "newer save");
        await service.UploadAsync(game);
        handler.Endpoints.Clear();
        var third = new CloudCatalog(client, cache); await third.RefreshAsync();
        Assert.Equal(1, handler.Endpoints.Count(e => e == "files/download")); // Only the new generation's marker.
        Assert.Equal(game.LastSnapshotId, third.Latest[game.Definition.GameId].SnapshotId);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"markers\":[],\"games\":[]}")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"markers\":null,\"games\":null}")]
    [InlineData("{\"markers\":[null,{}],\"games\":[null,{}]}")]
    public async Task AnUnusableCacheOnlyMeansDownloadingAgain(string content)
    {
        using var directory = new TempDirectory(); using var handler = new FakeDropboxHandler(); using var http = new HttpClient(handler);
        var client = new DropboxClient(http, new FakeTokens(), new());
        var (game, _) = await PublishedGame(directory, client);
        string cache = directory.File("cloud-cache.json");
        await File.WriteAllTextAsync(cache, content);
        handler.Endpoints.Clear();
        var catalog = new CloudCatalog(client, cache); await catalog.RefreshAsync();
        Assert.Equal(2, handler.Endpoints.Count(e => e == "files/download")); // game.json and the marker.
        Assert.Equal(game.LastSnapshotId, catalog.Latest[game.Definition.GameId].SnapshotId);
    }

    [Fact]
    public async Task ASavedMarkerThatDoesNotFitItsPathIsNotTrusted()
    {
        using var directory = new TempDirectory(); using var handler = new FakeDropboxHandler(); using var http = new HttpClient(handler);
        var client = new DropboxClient(http, new FakeTokens(), new());
        var (game, _) = await PublishedGame(directory, client);
        string cache = directory.File("cloud-cache.json");
        await new CloudCatalog(client, cache).RefreshAsync();
        // Point the saved marker at another snapshot id: it no longer matches its path, so it is fetched again.
        string text = await File.ReadAllTextAsync(cache);
        await File.WriteAllTextAsync(cache, text.Replace("\"snapshot_id\": \"" + game.LastSnapshotId + "\"", "\"snapshot_id\": \"20000101t000000z-00000000\"", StringComparison.Ordinal));
        handler.Endpoints.Clear();
        var catalog = new CloudCatalog(client, cache); await catalog.RefreshAsync();
        Assert.Equal(1, handler.Endpoints.Count(e => e == "files/download"));
        Assert.Equal(game.LastSnapshotId, catalog.Latest[game.Definition.GameId].SnapshotId);
    }

    [Theory]
    [InlineData("game_id")]
    [InlineData("snapshot_id")]
    [InlineData("content_hash")]
    [InlineData("locations")]
    [InlineData("display_name")]
    public async Task SavedEntriesWithMissingFieldsAreFetchedAgain(string field)
    {
        using var directory = new TempDirectory(); using var handler = new FakeDropboxHandler(); using var http = new HttpClient(handler);
        var client = new DropboxClient(http, new FakeTokens(), new());
        var (game, _) = await PublishedGame(directory, client);
        string cache = directory.File("cloud-cache.json");
        await new CloudCatalog(client, cache).RefreshAsync();
        var json = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(cache))!;
        foreach (var entry in json["markers"]!.AsArray().Select(m => m!["complete"]!.AsObject()).Concat(json["games"]!.AsArray().Select(g => g!["game"]!.AsObject())))
            if (entry.ContainsKey(field)) entry[field] = null;
        await File.WriteAllTextAsync(cache, json.ToJsonString());
        var catalog = new CloudCatalog(client, cache); await catalog.RefreshAsync();
        Assert.Equal(game.LastSnapshotId, catalog.Latest[game.Definition.GameId].SnapshotId);
        Assert.Equal(game.Definition.DisplayName, Assert.Single(catalog.Games).DisplayName);
    }

    [Fact]
    public async Task RetryingWithNothingPendingDoesNotCheckTheConnectionAgain()
    {
        using var directory = new TempDirectory(); using var handler = new FakeDropboxHandler(); using var http = new HttpClient(handler);
        var client = new DropboxClient(http, new FakeTokens(), new());
        var repository = new LocalRepository(directory.File("app")); var game = Fixtures.Game(directory); repository.Library.Games.Add(game);
        var snapshots = new SnapshotStore(client, repository, "account");
        int checks = 0;
        var service = new SyncService(client, repository, new CloudCatalog(client), snapshots, new FakeGameProcess(), new(repository.Root, new()),
            _ => { checks++; return Task.CompletedTask; });
        await service.RetryPendingAsync(game);
        Assert.Equal(0, checks);
        await File.WriteAllTextAsync(Path.Combine(game.Locations[0].Path, "slot.sav"), "saved");
        await snapshots.CreateAsync(game);
        await service.RetryPendingAsync(game);
        Assert.Equal(1, checks); // Checked once before publishing.
        Assert.False(snapshots.HasPending(game.Definition.GameId));
    }

    private static async Task<(LocalGame Game, SyncService Service)> PublishedGame(TempDirectory directory, DropboxClient client)
    {
        var repository = new LocalRepository(directory.File("app")); var game = Fixtures.Game(directory); repository.Library.Games.Add(game);
        var catalog = new CloudCatalog(client); await catalog.RegisterAsync(game.Definition);
        var service = new SyncService(client, repository, catalog, new SnapshotStore(client, repository, "account"), new FakeGameProcess(), new(repository.Root, new()));
        await File.WriteAllTextAsync(Path.Combine(game.Locations[0].Path, "slot.sav"), "saved");
        await service.BeforeLaunchAsync(game);
        return (game, service);
    }
}
