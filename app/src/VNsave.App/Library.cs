using System.Collections.Concurrent;
using System.Text.Json;

namespace VNsave.App;

public enum Link { None, Checking, Connected, Failed }
public enum GameState { Ready, Unset, Missing, Running, Unsent, Failed, Incoming, Changed }

// One game as the window shows it. Notice is the short form for the list, null when nothing is out of the ordinary;
// Sentence says in words what the sync will do next.
public sealed record GameEntry(CloudGame Cloud, LocalGame? Local, GameState State, PlayTotal? Play, TimeSpan? LastSession,
    IReadOnlyList<RecordRow> Record, bool HasSave, string? Notice, string Sentence)
{
    public string Id => Cloud.GameId;
    public string Title => Cloud.DisplayName;
    public bool CanStart => Local is not null && State is not (GameState.Missing or GameState.Running);
}

// The save folders as last read. The hash is taken again only when a name, size or time in them changed.
// A sync since then may have replaced the files, so the reading counts only together with the sync time it was made at.
public sealed record LocalSave(string Signature, string? ContentHash, DateTimeOffset? ModifiedUtc, DateTimeOffset? SyncedUtc);

// What the last listing of Dropbox held, kept on this PC so the record is there before the connection is, and without one.
public sealed record CloudView(SnapshotComplete[] Saves, CloudView.Session[] Sessions, CloudGame[] Games)
{
    public sealed record Session(string GameId, string Name);
    public static readonly CloudView Empty = new([], [], []);
}

// Turns what the runtime knows into what the window shows. It changes nothing in the library, the saves or Dropbox.
public sealed class Library(AppRuntime runtime)
{
    // Hashing more than this in the background would be felt; such a game is compared when it is started.
    private const long MaxBackgroundBytes = 200_000_000;
    private readonly ConcurrentDictionary<string, LocalSave> scans = new();
    private CloudView cloud = CloudView.Empty;
    private string CachePath => Path.Combine(runtime.Repository.Root, "record.json");

    public void LoadCache()
    {
        try
        {
            var read = JsonSerializer.Deserialize<CloudView>(File.ReadAllText(CachePath), JsonFormat.Options);
            cloud = new((read?.Saves ?? []).Where(s => s is { SnapshotId: not null, GameId: not null, ContentHash: not null, DeviceId: not null }).ToArray(),
                (read?.Sessions ?? []).Where(s => s is { GameId: not null, Name: not null }).ToArray(),
                (read?.Games ?? []).Where(g => g is { GameId: not null, DisplayName: not null, ExecutableName: not null, ProductName: not null, Engine: not null, Locations: not null }).ToArray());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { }
    }

    // Call when the catalogue may have been read again.
    public async Task KeepCloudAsync()
    {
        if (runtime.Catalog is not { Games.Count: > 0 } catalog) return;
        // The listing is read before a session is sent, so the one just played is not in it yet.
        var sessions = catalog.PlayTimeFiles.Select(f => (f.GameId, f.Name)).Concat(runtime.PlayTime?.Sent ?? []).Distinct();
        var view = new CloudView(catalog.Completed.Select(c => c.Complete).ToArray(), sessions.Select(s => new CloudView.Session(s.GameId, s.Name)).ToArray(), catalog.Games.ToArray());
        string before = JsonSerializer.Serialize(cloud, JsonFormat.Options), after = JsonSerializer.Serialize(view, JsonFormat.Options);
        cloud = view;
        if (before == after) return;
        try { await JsonFormat.SaveAtomicAsync(CachePath, view); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    // After disconnecting, the next account's games must not stand beside this one's.
    public void ForgetCloud()
    {
        cloud = CloudView.Empty;
        try { File.Delete(CachePath); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public Link Link => !runtime.SignedIn ? Link.None : runtime.ConnectionFailed ? Link.Failed : runtime.AccountName is null ? Link.Checking : Link.Connected;

    public IReadOnlyList<GameEntry> Read()
    {
        var local = runtime.Repository.Library.Games.ToArray();
        var sessions = cloud.Sessions.Select(s => (s.GameId, s.Name)).Concat(runtime.PlayTime?.Pending(local.Select(g => g.Definition.GameId)) ?? [])
            .Concat(runtime.PlayTime?.Sent ?? []).Distinct().ToArray();
        var totals = PlayTimeLog.Totals(sessions);
        var names = sessions.ToLookup(s => s.GameId, s => s.Name, StringComparer.OrdinalIgnoreCase);
        var saves = cloud.Saves.ToLookup(s => s.GameId, StringComparer.OrdinalIgnoreCase);
        var link = Link;
        return local.Select(g => g.Definition).Concat(cloud.Games).DistinctBy(g => g.GameId)
            .Select(game => Entry(game, local.FirstOrDefault(g => g.Definition.GameId == game.GameId), saves[game.GameId].ToArray(),
                names[game.GameId].ToArray(), totals.GetValueOrDefault(game.GameId), link)).ToArray();
    }

    private GameEntry Entry(CloudGame game, LocalGame? local, SnapshotComplete[] published, string[] sessions, PlayTotal? play, Link link)
    {
        var pending = local is null ? [] : Pending(game.GameId);
        // A generation is published before its local copy is removed.
        pending = pending.Where(p => published.All(s => s.SnapshotId != p.SnapshotId)).ToArray();
        var scan = scans.GetValueOrDefault(game.GameId) is { } read && read.SyncedUtc == local?.LastSyncUtc ? read : null;
        var latest = Newest(published);
        var outlook = local is null ? new(SyncAction.None, false, false, false) : Outlook.For(latest, pending, local, scan);

        bool exists = local is not null && File.Exists(local.ExecutablePath);
        string? error = local is null ? null : runtime.Errors.GetValueOrDefault(game.GameId);
        var state = local is null ? GameState.Unset : !exists ? GameState.Missing : runtime.Process.IsRunning(local.ExecutablePath) ? GameState.Running
            : pending.Length > 0 ? GameState.Unsent : error is not null ? GameState.Failed
            : outlook.Next == SyncAction.Download && latest is not null ? GameState.Incoming : outlook.Changed ? GameState.Changed : GameState.Ready;

        var record = SaveRecord.Build(new(runtime.Repository.Library.DeviceId)
        {
            Published = published, Pending = pending, Sessions = sessions, CurrentId = outlook.Empty ? null : local?.LastSnapshotId, Incoming = outlook.Next == SyncAction.Download,
            ChangedUtc = outlook.Changed ? scan?.ModifiedUtc : null
        });
        bool hasSave = published.Length > 0 || pending.Length > 0 || scan?.ContentHash is not null;
        var last = sessions.Select(name => PlayTimeLog.TryParse(name, out var started, out long seconds) ? (started, seconds) : default).OrderByDescending(s => s.started).FirstOrDefault();
        string? notice = state switch
        {
            GameState.Unset => "この PC では未設定", GameState.Missing => "ゲームが見つかりません", GameState.Running => "起動中",
            GameState.Unsent => "未送信のセーブがあります", GameState.Failed => "前回、同期できませんでした",
            GameState.Incoming => Elsewhere(latest) ? "もう 1 台に新しいセーブ" : "Dropbox に新しいセーブ", _ => null
        };
        return new(game, local, state, play, play is null ? null : TimeSpan.FromSeconds(last.seconds), record, hasSave, notice,
            Describe(state, link, outlook, error, latest, hasSave));
    }

    private bool Elsewhere(SnapshotComplete? save) => save is not null && save.DeviceId != runtime.Repository.Library.DeviceId;

    private string Describe(GameState state, Link link, Outlook outlook, string? error, SnapshotComplete? latest, bool hasSave)
    {
        bool reachable = link == Link.Connected;
        string source = Elsewhere(latest) ? "もう 1 台の PC " : "Dropbox ";
        switch (state)
        {
            case GameState.Unset:
                return latest is not null && !Elsewhere(latest) ? "この PC では登録を外してあります。設定すると、また続きから遊べます。"
                    : "もう 1 台の PC で遊んでいるゲームです。設定すると、ここでも続きから遊べます。";
            case GameState.Missing: return "ゲームが元の場所にありません。セーブの記録は残っています。";
            case GameState.Running: return "ゲームが起動しています。終わったあとに、「セーブ」から送れます。";
            case GameState.Failed: return "前回の処理を終えられませんでした。" + FirstLine(error!);
            case GameState.Unsent:
                return "まだ送っていないセーブがあります。" + (outlook.Next == SyncAction.Download ? source + "には、もっと新しいセーブがあります。"
                    : error is not null ? "前回は送れませんでした。" + FirstLine(error) : reachable ? "次に始めるときか、更新（F5）したときに送ります。" : "次につながったら送ります。");
            case GameState.Incoming when !reachable && link != Link.Checking: return source + "に新しいセーブがありますが、今は Dropbox につながっていません。";
            case GameState.Incoming:
                return outlook.Empty ? "この PC にはセーブがありません。始めると、先に最新のセーブを取り込みます。"
                    : outlook.Changed ? source + "に新しいセーブがあります。この PC のセーブはバックアップしてから、入れ替えます。"
                    : source + "に新しいセーブがあります。始めると、先に取り込みます。";
            case GameState.Changed: return outlook.Known ? "この PC のセーブが、前回の同期のあとに変わっています。次に始めるときに送ります。" : "この PC のセーブを、まだ送っていません。次に始めるときに送ります。";
        }
        return link switch
        {
            Link.None => "Dropbox につないでいません。この PC のセーブで遊べます。",
            Link.Failed => "Dropbox につながりません。この PC のセーブで遊べます。",
            Link.Checking => "最新のセーブがあるか、Dropbox を確認しています。",
            _ when !hasSave => "まだセーブがありません。遊び終わると、自動で送ります。",
            _ when Elsewhere(latest) => "もう 1 台の最新のセーブを、この PC に取り込み済みです。",
            _ => "最新のセーブは、この PC から送ったものです。"
        };
    }

    private static string FirstLine(string text) => text.Split('\n')[0].Trim();
    private static SnapshotComplete? Newest(IEnumerable<SnapshotComplete> saves) =>
        saves.OrderByDescending(s => s.SavedAtUtc).ThenByDescending(s => s.SnapshotId, StringComparer.Ordinal).FirstOrDefault();

    // The marker alone; the store checks every byte before it sends one.
    private SnapshotComplete[] Pending(string gameId)
    {
        string root = Path.Combine(runtime.Repository.PendingRoot, gameId);
        var found = new List<SnapshotComplete>();
        try
        {
            if (!Directory.Exists(root)) return [];
            foreach (string path in Directory.EnumerateDirectories(root).Where(p => RunIds.IsValid(Path.GetFileName(p))).Order(StringComparer.Ordinal))
                if (JsonSerializer.Deserialize<SnapshotComplete>(File.ReadAllText(Path.Combine(path, "complete.json")), JsonFormat.Options) is { SnapshotId: not null } complete) found.Add(complete);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return found.ToArray();
    }

    // Reads the saves of one game on this PC. True when what the window says about it may have changed.
    // A running game is left alone: a file open for reading could make its own write fail.
    public async Task<bool> ScanAsync(LocalGame game, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(game.ExecutablePath) || runtime.Process.IsRunning(game.ExecutablePath)) return false;
            var files = game.Locations.SelectMany(l => SaveFiles.Enumerate(l)).Select(p => new FileInfo(p)).ToArray();
            string signature = string.Join('\n', files.Select(f => f.FullName + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks).Order(StringComparer.OrdinalIgnoreCase));
            var (id, synced) = (game.Definition.GameId, game.LastSyncUtc);
            if (scans.TryGetValue(id, out var known) && known.Signature == signature)
            {
                if (known.SyncedUtc == synced) return false;
                scans[id] = known with { SyncedUtc = synced };
                return true;
            }
            if (files.Sum(f => f.Length) > MaxBackgroundBytes) return scans.TryRemove(id, out _);
            var state = await SaveArchive.ScanAsync(game.Locations, ct);
            scans[id] = new(signature, state.ContentHash, state.ModifiedUtc, synced);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or UserError) { return false; }
    }
}

// What starting the game would do, by the same rule as the sync itself. Before the saves were read, they are taken to be as last synced.
// Known: this PC has synced the game before. Empty: it has no save of it now.
public sealed record Outlook(SyncAction Next, bool Changed, bool Known, bool Empty)
{
    public static Outlook For(SnapshotComplete? cloud, IReadOnlyList<SnapshotComplete> pending, LocalGame game, LocalSave? scan)
    {
        // Unsent generations go out first, in this order, and the last one becomes this PC's own.
        string? baseId = game.LastSnapshotId, baseHash = game.LastContentHash;
        foreach (var save in pending)
        {
            (baseId, baseHash) = (save.SnapshotId, save.ContentHash);
            if (cloud is null || save.SavedAtUtc > cloud.SavedAtUtc) cloud = save;
        }
        string? hash = scan is null ? baseHash : scan.ContentHash;
        var modified = scan is null ? game.LastSyncUtc : scan.ModifiedUtc;
        return new(SyncDecision.Decide(cloud, hash, modified, baseId, baseHash), hash is not null && hash != baseHash && hash != cloud?.ContentHash, baseId is not null, hash is null);
    }
}
