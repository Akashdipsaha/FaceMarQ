using FaceMarq.Bridge.Api;

namespace FaceMarq.Bridge;

/// <summary>Where the import stands. Kept in memory and shown on the page while it works.</summary>
internal sealed class Run(IEnumerable<string> stages, CancellationToken app) : IDisposable
{
    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;
    private readonly SmartFaceStage[] _stages = [.. stages.Select(s => new SmartFaceStage(s, StageState.Waiting, 0, 0))];
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(app);
    private Progress? _progress;

    public CancellationToken Cancel => _stop.Token;
    public void Stop() => _stop.Cancel();
    public void Show(Progress progress) => _progress = progress;
    public SmartFaceRun Now => new(_started, _stop.IsCancellationRequested, [.. _stages]);

    public async Task Begin(string title)
    {
        Cancel.ThrowIfCancellationRequested();
        for (var i = 0; i < _stages.Length; i++)
        {
            if (_stages[i].State == StageState.Running) _stages[i] = _stages[i] with { State = StageState.Done };
            if (_stages[i].Title == title) _stages[i] = _stages[i] with { State = StageState.Running };
        }
        if (_progress is not null) await _progress.Report(_stages.Count(s => s.State == StageState.Done), _stages.Length);
    }

    /// <param name="total">0 when nobody knows how much there is.</param>
    public void Report(int done, int total)
    {
        Cancel.ThrowIfCancellationRequested();
        var i = Array.FindIndex(_stages, s => s.State == StageState.Running);
        if (i >= 0) _stages[i] = _stages[i] with { Done = done, Total = total == 0 ? 0 : Math.Max(done, total) };
    }

    public void Dispose() => _stop.Dispose();
}

/// <summary>Import and following never work at the same time, so SmartFace sees one connection at most.</summary>
internal sealed class Gate
{
    private readonly SemaphoreSlim _one = new(1, 1);
    public Run? Run { get; set; }

    public async Task<IDisposable?> TryEnter(TimeSpan patience, CancellationToken cancel = default) => await _one.WaitAsync(patience, cancel) ? new Turn(_one) : null;

    private sealed class Turn(SemaphoreSlim one) : IDisposable
    {
        private int _left;
        public void Dispose() { if (Interlocked.Exchange(ref _left, 1) == 0) one.Release(); }
    }
}

/// <summary>Collects what is shown at the end.</summary>
internal sealed class Report
{
    private const int LinesShown = 200;
    private readonly List<(string Key, string Title, string Meaning, bool Decide, List<ImportNoteLine> Lines)> _notes = [];
    private readonly Dictionary<string, ImportCount> _counts = [];

    public IReadOnlyList<ImportCount> Counts => [.. _counts.Values];
    public IReadOnlyList<ImportNote> Notes => [.. _notes.OrderByDescending(n => n.Decide).Select(n => new ImportNote(n.Key, n.Title, n.Meaning, n.Decide, n.Lines.Count, [.. n.Lines.Take(LinesShown)]))];
    public int Changes => _counts.Values.Sum(c => c.Added + c.Changed);

    public void Count(string name, int read = 0, int added = 0, int changed = 0, int same = 0, int left = 0)
    {
        var c = _counts.GetValueOrDefault(name) ?? new(name, 0, 0, 0, 0, 0);
        _counts[name] = new(name, c.Read + read, c.Added + added, c.Changed + changed, c.Same + same, c.Left + left);
    }

    /// <param name="decide">Somebody should do something about it, as opposed to just knowing.</param>
    public void Note(string key, string title, string meaning, bool decide, string line, string? detail = null, string? link = null)
    {
        var i = _notes.FindIndex(n => n.Key == key);
        if (i < 0) { i = _notes.Count; _notes.Add((key, title, meaning, decide, [])); }
        _notes[i].Lines.Add(new(line, detail, link));
    }
}
