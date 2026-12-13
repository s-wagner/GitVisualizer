using System.Collections.Immutable;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.App;

/// <summary>Everything the graph view needs to draw one state.</summary>
public sealed record GraphContent(RepositoryState State, HistoryLayout History, ObjectLayout Objects, ObjectId? SelectedCommit);

/// <summary>Display options for the objects beside the commits.</summary>
public sealed record ObjectOptions(bool ShowObjects = false, bool ShowIndex = false, bool ShowDangling = false);

/// <summary>
/// The opened repository together with selection and options. All work is done in the background,
/// events are raised on background threads.
/// </summary>
public sealed class RepositorySession : IAsyncDisposable
{
    private readonly GitRepositoryReader _reader;
    private readonly RepositoryMonitor _monitor;
    private readonly Lock _lock = new();
    private readonly Lock _queueLock = new();
    private Task _queue = Task.CompletedTask;
    private RepositoryState? _state;
    private HistoryLayout? _history;
    private ObjectId? _selected;
    private ImmutableHashSet<ObjectId> _expandedTrees = [];
    private ObjectOptions _options = new();

    private RepositorySession(GitRepositoryReader reader)
    {
        _reader = reader;
        _monitor = new RepositoryMonitor(reader);
        _monitor.StateChanged += state => Update(() =>
        {
            _history = HistoryLayout.Create(state, _history);
            _state = state;
            if (_selected is { } id && !_history.ById.ContainsKey(id)) _selected = null;
        });
        _monitor.Failed += e => MessageChanged?.Invoke(e.Message);
        _monitor.Recovered += () => MessageChanged?.Invoke(null);
    }

    public event Action<GraphContent>? ContentChanged;

    /// <summary>Text to display while the repository cannot be read, null as soon as it can be read again.</summary>
    public event Action<string?>? MessageChanged;

    public string RootDirectory => _reader.RootDirectory;

    /// <exception cref="RepositoryException">The path cannot be opened. The message is meant for the user.</exception>
    public static RepositorySession Open(string path) => new(GitRepositoryReader.Open(path));

    public void Start() => _monitor.Start();

    public void Refresh() => _monitor.Refresh();

    public Task SelectCommitAsync(ObjectId? id) => Enqueue(() => _selected = id);

    public Task ToggleTreeAsync(ObjectId id) =>
        Enqueue(() => _expandedTrees = _expandedTrees.Contains(id) ? _expandedTrees.Remove(id) : _expandedTrees.Add(id));

    public Task SetOptionsAsync(ObjectOptions options) => Enqueue(() =>
    {
        _options = options;
        // Without a selection there would be nothing to see.
        if (options.ShowObjects && _selected is null && _state?.Head.Target is { } head && _history!.ById.ContainsKey(head)) _selected = head;
    });

    /// <summary>Changes are applied one after the other, otherwise an older one could overwrite a newer one.</summary>
    private Task Enqueue(Action change)
    {
        lock (_queueLock)
        {
            return _queue = _queue.ContinueWith(_ => Update(change), TaskScheduler.Default);
        }
    }

    private void Update(Action change)
    {
        lock (_lock)
        {
            change();
            if (_state is null || _history is null) return;
            var selection = new ObjectSelection
            {
                Commits = _options.ShowObjects && _selected is { } id ? [id] : [],
                ExpandedTrees = _expandedTrees,
                Index = _options.ShowIndex ? _state.Index ?? [] : [],
                Dangling = _options.ShowDangling ? FindDanglingObjects(_state) : ImmutableDictionary<ObjectId, ObjectType>.Empty
            };
            ContentChanged?.Invoke(new GraphContent(_state, _history, ObjectLayout.Create(_history, selection, _reader.ReadTree), _selected));
        }
    }

    private ImmutableDictionary<ObjectId, ObjectType> FindDanglingObjects(RepositoryState state)
    {
        try
        {
            return _reader.FindDanglingObjects(state);
        }
        catch (RepositoryException)
        {
            // The monitor notices the cause as well and reports it.
            return ImmutableDictionary<ObjectId, ObjectType>.Empty;
        }
    }

    public ValueTask DisposeAsync() => _monitor.DisposeAsync();
}
