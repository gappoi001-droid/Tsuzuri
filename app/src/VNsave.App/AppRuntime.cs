using System.Diagnostics;
using VNsave.Core;

namespace VNsave.App;

public sealed class AppRuntime : IDisposable
{
    public LocalRepository Repository { get; }
    public KnownFolders Known { get; }
    public GameDetector Detector { get; }
    public IGameProcess Process { get; }
    public SecretRedactor Redactor { get; } = new();
    public ActivityLog Log { get; }
    public string? AccountName { get; private set; }
    public Dictionary<string, string> Errors { get; } = [];
    public CloudCatalog Catalog { get; private set; } = null!;
    public SnapshotStore Snapshots { get; private set; } = null!;
    public PlayTimeLog PlayTime { get; private set; } = null!;
    private readonly ICredentialStore credentials;
    private readonly HttpClient http;
    private readonly string defaults;
    private AppSettings settings = new();
    private TokenProvider tokens = null!;
    private DropboxClient client = null!;
    private FileStream? appLock;

    // defaultConfig is the JSON copied to settings.json under root on the first run.
    public AppRuntime(string root, string defaultConfig, KnownFolders? known = null, ICredentialStore? credentials = null,
        HttpClient? http = null, IGameProcess? process = null)
    {
        Repository = new(root);
        defaults = defaultConfig;
        Known = known ?? KnownFolders.Windows();
        Detector = new(Known);
        this.credentials = credentials ?? new WindowsCredentialStore();
        this.http = http ?? new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(5) };
        Process = process ?? new GameProcess();
        Log = new(root, Redactor);
    }

    // True once the lock is held and the settings and registrations are loaded. Before that, or if it failed, the library is
    // empty and any save would replace the registrations on disk.
    public bool Ready { get; private set; }

    public async Task InitializeAsync(CancellationToken ct)
    {
        appLock = Repository.AcquireLock();
        string config = Path.Combine(Repository.Root, "settings.json");
        if (!File.Exists(config)) await JsonFormat.SaveAtomicAsync(config, AppSettings.Parse(defaults), ct);
        try { settings = AppSettings.Load(config); }
        catch (System.Text.Json.JsonException) { throw new UserError("接続設定を読み込めません。次のファイルを削除すると、次回の起動で作り直します。\n" + config); }
        await Repository.LoadAsync(ct);
        ResetConnection();
        Ready = true;
        if (credentials.Read() is not null)
        {
            await CheckConnectionAsync(ct);
            await RetryPendingAllAsync(ct);
            await Catalog.RefreshAsync(ct);
        }
    }

    public async Task RetryPendingAllAsync(CancellationToken ct)
    {
        foreach (var game in Repository.Library.Games)
        {
            if (!File.Exists(game.ExecutablePath) || Process.IsRunning(game.ExecutablePath)) continue;
            try
            {
                await Service().RetryPendingAsync(game, ct);
                Errors.Remove(game.Definition.GameId);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Errors[game.Definition.GameId] = Redactor.FormatError(error);
                Log.Write(Errors[game.Definition.GameId]);
            }
        }
    }

    private void ResetConnection()
    {
        tokens = new(http, settings, credentials, Redactor);
        client = new(http, tokens, Redactor);
        Catalog = new(client, Path.Combine(Repository.Root, "cloud-cache.json"));
        Snapshots = new(client, Repository, settings.AppKey + ":" + Repository.Library.AccountId);
        PlayTime = new(client, Repository);
    }

    public async Task ConnectAsync(CancellationToken ct)
    {
        using var receiver = OAuthLoopback.Start(settings.RedirectHost, settings.RedirectPorts);
        string verifier = Pkce.GenerateVerifier();
        string state = Pkce.GenerateState();
        Redactor.Register(state);
        Redactor.Register(verifier);
        var uri = Pkce.AuthorizationUri(settings, receiver.RedirectUri, state, Pkce.Challenge(verifier));
        System.Diagnostics.Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        string code = await receiver.WaitForCodeAsync(state, ct);
        ResetConnection();
        await tokens.ExchangeCodeAsync(code, verifier, receiver.RedirectUri, ct);
        await CheckConnectionAsync(ct);
        await RetryPendingAllAsync(ct);
        await Catalog.RefreshAsync(ct);
        Log.Write("Dropbox に接続しました。");
    }

    public bool SignedIn => credentials.Read() is not null;
    // Set when the last check could not reach or use the account, so the header can tell that apart from never connecting.
    public bool ConnectionFailed { get; private set; }
    // Only a signed-in connection can fail; without one the header must keep offering to connect.
    public void MarkConnectionFailed() => ConnectionFailed = SignedIn;

    public async Task CheckConnectionAsync(CancellationToken ct)
    {
        if (credentials.Read() is null) throw new ConnectionUnavailableException();
        try
        {
            var account = await client.GetCurrentAccountAsync(ct);
            string id = account.GetProperty("account_id").GetString()!;
            if (Repository.Library.AccountId is { } previous && previous != id)
                throw new UserError("登録済みのゲームとは別の Dropbox アカウントです。元のアカウントで接続してください。");
            Repository.Library.AccountId = id;
            await Repository.SaveAsync(ct);
            AccountName = account.GetProperty("name").GetProperty("display_name").GetString();
            Snapshots = new(client, Repository, settings.AppKey + ":" + id);
            ConnectionFailed = false;
        }
        catch (Exception error) when (error is not OperationCanceledException) { ConnectionFailed = true; throw; }
    }

    public SyncService Service()
    {
        if (Repository.Library.AccountId is null) throw new UserError("先に Dropbox へ接続してください。");
        return new(client, Repository, Catalog, Snapshots, Process, Log, CheckConnectionAsync, PlayTime);
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        try { if (credentials.Read() is not null) await client.RevokeAsync(ct); }
        finally { credentials.Delete(); AccountName = null; ConnectionFailed = false; ResetConnection(); }
        Log.Write("Dropbox の接続を解除しました。");
    }

    public async Task RegisterAsync(LocalGame game, bool newCloudGame, CancellationToken ct)
    {
        GameDetector.ValidateExecutable(game.ExecutablePath);
        SaveLocationValidator.Validate(game.Locations, Repository.Library.Games);
        if (Repository.Library.Games.Any(g => g.Definition.GameId == game.Definition.GameId)) throw new UserError("このゲームは登録済みです。");
        var duplicate = GameMatching.Registered(Repository.Library.Games,
            new GameIdentity(game.ExecutablePath, game.Definition.DisplayName, game.Definition.ProductName, ""));
        if (duplicate is not null) throw new UserError("同じゲームが登録されています。登録先: " + duplicate.ExecutablePath);
        await CheckConnectionAsync(ct);
        if (newCloudGame) await Catalog.RegisterAsync(game.Definition, ct);
        Repository.Library.Games.Add(game);
        try { await Repository.SaveAsync(ct); }
        catch { Repository.Library.Games.Remove(game); throw; }
        await Catalog.RefreshAsync(ct);
        if (!newCloudGame) await Service().BeforeLaunchAsync(game, ct);
        Log.Write(game.Definition.DisplayName + ": この PC に登録しました。");
    }

    public async Task RelinkAsync(LocalGame existing, LocalGame updated, CancellationToken ct)
    {
        GameDetector.ValidateExecutable(updated.ExecutablePath);
        if (Process.IsRunning(existing.ExecutablePath) || Process.IsRunning(updated.ExecutablePath))
            throw new UserError("ゲームの起動中は実行ファイルを変更できません。");
        SaveLocationValidator.Validate(updated.Locations, Repository.Library.Games.Where(g => g != existing));
        int index = Repository.Library.Games.IndexOf(existing);
        if (index < 0) throw new UserError("対象のゲームが見つかりません。");
        Repository.Library.Games[index] = updated;
        try { await Repository.SaveAsync(ct); }
        catch { Repository.Library.Games[index] = existing; throw; }
        Errors.Remove(existing.Definition.GameId);
        Log.Write(updated.Definition.DisplayName + ": 実行ファイルの場所を更新しました。");
    }

    public void Dispose()
    {
        appLock?.Dispose();
        http.Dispose();
    }
}
