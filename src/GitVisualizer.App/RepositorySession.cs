using System.Collections.Immutable;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.App;

/// <summary>Everything the window needs to display one state.</summary>
/// <param name="SelectedCommit">The selected commit or the commit a selected ref points to.</param>
/// <param name="Ancestors">Ancestors of the selected commit, including itself.</param>
/// <param name="Tracking">Distance to the upstream by full name of the branch.</param>
/// <param name="LostCommit">What the reflog knows about the selected commit, null if the commit is reachable.</param>
/// <param name="Events">Observed changes, the newest first.</param>
/// <param name="Files">Index and last commit, null if the repository has no index.</param>
public sealed record GraphContent(
    RepositoryState State,
    HistoryLayout History,
    ObjectLayout Objects,
    Selection? Selection,
    ObjectId? SelectedCommit,
    IReadOnlySet<ObjectId> Ancestors,
    ImmutableDictionary<string, Tracking> Tracking,
    LostCommit? LostCommit,
    ImmutableArray<RepositoryEvent> Events,
    IndexContent? Files,
    ViewOptions View);

/// <summary>Display options for the objects beside the commits.</summary>
public sealed record ObjectOptions(bool ShowObjects = false, bool ShowIndex = false, bool ShowDangling = false);

/// <summary>
/// The opened repository together with selection and options. All work is done in the background,
/// events are raised on background threads.
/// </summary>
public sealed class RepositorySession : IAsyncDisposable
{
    public const int MaxEvents = 200;

    private readonly GitRepositoryReader _reader;
    private readonly RepositoryMonitor _monitor;
    private readonly Lock _lock = new();
    private readonly Lock _queueLock = new();
    private Task _queue = Task.CompletedTask;
    private RepositoryState? _state;
    private HistoryLayout? _history;
    private ImmutableDictionary<string, Tracking> _tracking = ImmutableDictionary<string, Tracking>.Empty;
    private ImmutableArray<RepositoryEvent> _events = [];
    private IndexContent? _files;
    private Selection? _selection;
    private ImmutableHashSet<ObjectId> _expandedCommits = [];
    private ImmutableHashSet<ObjectId> _expandedTrees = [];
    private ObjectOptions _objects = new();
    private ViewOptions _view;

    private RepositorySession(GitRepositoryReader reader, ViewOptions view)
    {
        _reader = reader;
        _view = view;
        _monitor = new RepositoryMonitor(reader);
        _monitor.StateChanged += state => Update(() =>
        {
            // While unreachable commits are still searched, it is unknown which commits are new.
            if (_state is { IsComplete: true } previous && state.IsComplete)
                _events = [.. StateComparison.Compare(previous, state, _reader.ReadTree, DateTimeOffset.Now).Reverse().Concat(_events).Take(MaxEvents)];
            // The same object tells the view that there is nothing to update.
            if (_state is null || !HaveSameFiles(_state, state) || _files is { IsComplete: false }) _files = IndexContent.Create(state, _reader.ReadTree);
            _state = state;
            _tracking = Ancestry.GetTracking(state);
            if (_selection?.IsValid(state) == false) _selection = null;
            Arrange();
        });
        _monitor.Failed += e => MessageChanged?.Invoke(e.Message);
        _monitor.Recovered += () => MessageChanged?.Invoke(null);
    }

    public event Action<GraphContent>? ContentChanged;

    /// <summary>Text to display while the repository cannot be read, null as soon as it can be read again.</summary>
    public event Action<string?>? MessageChanged;

    public string RootDirectory => _reader.RootDirectory;

    /// <summary>All directories that belong to the repository.</summary>
    public ImmutableArray<string> Directories => [_reader.RootDirectory, .. _reader.WatchedDirectories];

    /// <summary>False if changes are only found by checking regularly.</summary>
    public bool ReceivesEvents => _monitor.ReceivesEvents;

    /// <exception cref="RepositoryException">The path cannot be opened. The message is meant for the user.</exception>
    public static RepositorySession Open(string path, ViewOptions? view = null) => new(GitRepositoryReader.Open(path), view ?? new ViewOptions());

    public void Start() => _monitor.Start();

    public void Refresh() => _monitor.Refresh();

    public Task SelectAsync(Selection? selection) => Enqueue(() =>
    {
        _selection = _state is not null && selection?.IsValid(_state) == false ? null : selection;
        ExpandSelection();
    });

    /// <summary>Displays the single commits of a collapsed section.</summary>
    public Task ExpandSectionAsync(ObjectId id) => Enqueue(() =>
    {
        _expandedCommits = _expandedCommits.Add(id);
        Arrange();
    });

    public Task ToggleTreeAsync(ObjectId id) =>
        Enqueue(() => _expandedTrees = _expandedTrees.Contains(id) ? _expandedTrees.Remove(id) : _expandedTrees.Add(id));

    public Task SetObjectOptionsAsync(ObjectOptions options) => Enqueue(() =>
    {
        _objects = options;
        // Without a selection there would be nothing to see.
        if (options.ShowObjects && _state?.Head.Target is { } head && _selection?.GetCommit(_state) is null && _state.Commits.ContainsKey(head))
        {
            _selection = new CommitSelection(head);
            ExpandSelection();
        }
    });

    public Task SetViewOptionsAsync(ViewOptions options) => Enqueue(() =>
    {
        // Switching the option off and on again collapses all sections.
        if (!options.CollapseSections) _expandedCommits = [];
        _view = options;
        Arrange();
        ExpandSelection();
    });

    /// <summary>Compares a commit with its first parent.</summary>
    /// <returns>Null if the parent is not available.</returns>
    public Task<TreeChanges?> ReadChangesAsync(RepositoryState state, Commit commit) => Task.Run(() =>
    {
        if (commit.Parents.IsEmpty) return TreeComparison.Compare(null, commit.Tree, _reader.ReadTree);
        return state.Commits.TryGetValue(commit.Parents[0], out var parent) && !state.ShallowCommits.Contains(commit.Id)
            ? TreeComparison.Compare(parent.Tree, commit.Tree, _reader.ReadTree)
            : null;
    });

    public Task<TagObject?> ReadTagAsync(ObjectId id) => Task.Run(() => _reader.ReadTag(id));

    private static bool HaveSameFiles(RepositoryState a, RepositoryState b) =>
        a.Head.Target == b.Head.Target && a.IndexProblem == b.IndexProblem && a.Index.HasValue == b.Index.HasValue
        && (a.Index is not { } index || index.SequenceEqual(b.Index!.Value));

    /// <summary>The selected commit must not be hidden in a collapsed section.</summary>
    private void ExpandSelection()
    {
        if (_state is null || _history is null || _selection?.GetCommit(_state) is not { } id) return;
        if (_history.ById.GetValueOrDefault(id)?.Kind != CommitNodeKind.Section) return;
        _expandedCommits = _expandedCommits.Add(id);
        Arrange();
    }

    private void Arrange()
    {
        if (_state is null) return;
        _history = HistoryLayout.Create(_state, _history, new HistoryOptions
        {
            ShowUnreachable = _view.ShowUnreachable,
            CollapseSections = _view.CollapseSections,
            ExpandedCommits = _expandedCommits
        });
    }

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
            var selected = _selection?.GetCommit(_state);
            // Objects are placed beside the commits, for which there is no room in the horizontal arrangement yet.
            var objects = _view.IsHorizontal ? new ObjectOptions() : _objects;
            var objectSelection = new ObjectSelection
            {
                Commits = objects.ShowObjects && selected is { } id ? [id] : [],
                ExpandedTrees = _expandedTrees,
                Index = objects.ShowIndex ? _state.Index ?? [] : [],
                Dangling = objects.ShowDangling ? FindDanglingObjects(_state) : ImmutableDictionary<ObjectId, ObjectType>.Empty
            };
            ContentChanged?.Invoke(new GraphContent(
                _state, _history, ObjectLayout.Create(_history, objectSelection, _reader.ReadTree), _selection, selected,
                selected is { } start ? Ancestry.Find(_state, start) : ImmutableHashSet<ObjectId>.Empty, _tracking,
                selected is { } lost && _state.UnreachableCommits.Contains(lost) ? LostCommit.Find(_state, lost) : null, _events, _files, _view));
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
