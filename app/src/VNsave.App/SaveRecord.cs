namespace VNsave.App;

public enum Place { Unknown, ThisPc, OtherPc }
public enum RowMark { None, Here, Unsent, Changed, Incoming }

// One line of the save record. Played is set when a play session belongs to it.
public sealed record RecordRow(DateTimeOffset At, Place Place, string Text, TimeSpan? Played = null, RowMark Mark = RowMark.None)
{
    // Not in Dropbox yet.
    public bool LocalOnly => Mark is RowMark.Unsent or RowMark.Changed;
}

// What the record is made from. Everything is already on this PC: the catalogue's completion markers and play-time file names,
// the unsent generations, and the scan of the save folders.
public sealed record RecordSource(string DeviceId)
{
    public IReadOnlyCollection<SnapshotComplete> Published { get; init; } = [];
    public IReadOnlyCollection<SnapshotComplete> Pending { get; init; } = [];
    // Names of play-time files; the start and the length are part of the name, the PC is not.
    public IReadOnlyCollection<string> Sessions { get; init; } = [];
    // The generation this PC last sent or received.
    public string? CurrentId { get; init; }
    // Set when the saves on this PC differ from that generation, e.g. after playing without Tsuzuri.
    public DateTimeOffset? ChangedUtc { get; init; }
    // True when starting the game would bring in the newest generation first.
    public bool Incoming { get; init; }
}

public static class SaveRecord
{
    public const int MaxRows = 60;
    // A save is captured once the files settle after the game exits: at least 3 seconds, at most 30, plus the copy itself.
    private static readonly TimeSpan CaptureWindow = TimeSpan.FromMinutes(3);

    public static IReadOnlyList<RecordRow> Build(RecordSource source)
    {
        var sessions = source.Sessions.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => (Ok: PlayTimeLog.TryParse(name, out var started, out long seconds), Started: started, Length: TimeSpan.FromSeconds(seconds)))
            .Where(s => s.Ok).Select(s => (s.Started, s.Length)).ToList();
        string? newest = CloudIndex.Latest(source.Published.Select(c => new CompletedSnapshot("", c))).Values.FirstOrDefault()?.SnapshotId;
        bool unsent = source.Pending.Count > 0;

        var rows = new List<RecordRow>();
        foreach (var (save, pending) in source.Published.Select(s => (s, false)).Concat(source.Pending.Select(s => (s, true))).OrderBy(s => s.s.SavedAtUtc))
        {
            TimeSpan? played = null;
            var session = sessions.Where(s => save.SavedAtUtc - (s.Started + s.Length) is var gap && gap >= TimeSpan.Zero && gap <= CaptureWindow)
                .OrderByDescending(s => s.Started + s.Length).Cast<(DateTimeOffset Started, TimeSpan Length)?>().FirstOrDefault();
            if (session is { } match) { sessions.Remove(match); played = match.Length; }

            string text = played is { } length ? PlayTimeLog.Format(length) + "遊んで保存" : pending ? "セーブを保存"
                : save.BaseSnapshotId is null ? "最初に送ったセーブ" : "セーブを送信";
            var mark = pending ? RowMark.Unsent
                : source.Incoming && save.SnapshotId == newest ? RowMark.Incoming
                // With newer files on this PC, the generation it last synced is no longer what it has.
                : save.SnapshotId == source.CurrentId && !unsent && source.ChangedUtc is null ? RowMark.Here : RowMark.None;
            rows.Add(new(save.SavedAtUtc, save.DeviceId == source.DeviceId ? Place.ThisPc : Place.OtherPc, text, played, mark));
        }
        // Played without a save to show for it: nothing changed, or the save was pruned. The file name does not say which PC.
        rows.AddRange(sessions.Select(s => new RecordRow(s.Started + s.Length, Place.Unknown, PlayTimeLog.Format(s.Length) + "遊んだ", s.Length)));
        if (source.ChangedUtc is { } changed && !unsent) rows.Add(new(changed, Place.ThisPc, "この PC で変わったセーブ", null, RowMark.Changed));
        return rows.OrderByDescending(r => r.At).ToArray();
    }
}
