using System.Collections.Immutable;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.App;

/// <summary>Everything the window needs to display one state.</summary>
/// <param name="SelectedCommit">The selected commit or the commit a selected ref points to. It stays the same if one of its objects is selected.</param>
/// <param name="Ancestors">Ancestors of the selected commit, including itself.</param>
/// <param name="Tracking">Distance to the upstream by full name of the branch.</param>
/// <param name="LostCommit">What the reflog knows about the selected commit, null if the commit is reachable.</param>
/// <param name="Events">Observed changes, the newest first.</param>
/// <param name="Files">Index and last commit, null if the repository has no index.</param>
/// <param name="ObjectView">Options that are really applied.</param>
/// <param name="PinnedCommits">Commits whose objects stay visible.</param>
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
    ViewOptions View,
    ObjectOptions ObjectView,
    ImmutableArray<ObjectId> PinnedCommits)
{
    public bool CanShowAllObjects => State.IsComplete && State.ObjectCount <= ObjectOptions.MaxObjects;
}

/// <summary>Display options for the objects beside the commits. The others only have an effect together with the first one.</summary>
/// <param name="ShowAll">Displays the objects of all commits unless there are too many.</param>
public sealed record ObjectOptions(bool ShowObjects = false, bool ShowIndex = false, bool ShowDangling = false, bool ShowAll = false)
{
    public const int MaxObjects = 300;
}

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

    /// <summary>The last selected commit, ref or HEAD. It determines which objects are displayed.</summary>
    private Selection? _commitSelection;

    private ImmutableHashSet<ObjectId> _expandedCommits = [];
    private ImmutableHashSet<ObjectId> _expandedTrees = [];
    private ImmutableHashSet<ObjectId> _collapsedTrees = [];
    private ImmutableArray<ObjectId> _pinnedCommits = [];
    private bool _isIndexExpanded;
    private (RepositoryState State, ImmutableDictionary<ObjectId, ObjectType> Objects)? _dangling;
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
            if (_commitSelection?.IsValid(state) == false) _commitSelection = null;
            if (_selection is not ObjectViewSelection) _selection = _commitSelection;
            _pinnedCommits = [.. _pinnedCommits.Where(state.Commits.ContainsKey)];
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
        if (_state is not null && selection?.IsValid(_state) == false) selection = null;
        // From an object the way back leads to its commit.
        if (selection is null && _selection is ObjectViewSelection) selection = _commitSelection;
        _selection = selection;
        if (selection is ObjectViewSelection) return;
        _commitSelection = selection;
        ExpandSelection();
    });

    /// <summary>Displays the single commits of a collapsed section.</summary>
    public Task ExpandSectionAsync(ObjectId id) => Enqueue(() =>
    {
        _expandedCommits = _expandedCommits.Add(id);
        Arrange();
    });

    /// <param name="id">Tree whose entries are displayed or hidden, null for the unchanged files in the index.</param>
    public Task ToggleObjectAsync(ObjectId? id) => Enqueue(() =>
    {
        if (id is not { } tree) _isIndexExpanded = !_isIndexExpanded;
        else if (_state is not null && GetObjectOptions(_state).ShowAll) _collapsedTrees = Toggle(_collapsedTrees, tree);
        else _expandedTrees = Toggle(_expandedTrees, tree);
    });

    private static ImmutableHashSet<ObjectId> Toggle(ImmutableHashSet<ObjectId> set, ObjectId id) => set.Contains(id) ? set.Remove(id) : set.Add(id);

    /// <summary>The objects of a pinned commit stay visible if something else is selected.</summary>
    public Task TogglePinAsync(ObjectId id) => Enqueue(() => _pinnedCommits = _pinnedCommits.Contains(id) ? _pinnedCommits.Remove(id) : _pinnedCommits.Add(id));

    public Task SetObjectOptionsAsync(ObjectOptions options) => Enqueue(() =>
    {
        _objects = options;
        // Without a selection there would be nothing to see. HEAD also leads to the commits that are created later.
        if (options.ShowObjects && _state?.Head.Target is { } head && _commitSelection?.GetCommit(_state) is null && _state.Commits.ContainsKey(head))
        {
            _selection = _commitSelection = new HeadSelection(null);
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

    /// <returns>Null if the object does not exist or cannot be read.</returns>
    public Task<ObjectContent?> ReadContentAsync(ObjectId id) => Task.Run(() => _reader.ReadContent(id));

    private static bool HaveSameFiles(RepositoryState a, RepositoryState b) =>
        a.Head.Target == b.Head.Target && a.IndexProblem == b.IndexProblem && a.Index.HasValue == b.Index.HasValue
        && (a.Index is not { } index || index.SequenceEqual(b.Index!.Value));

    /// <summary>The selected commit must not be hidden in a collapsed section.</summary>
    private void ExpandSelection()
    {
        if (_state is null || _history is null || _commitSelection?.GetCommit(_state) is not { } id) return;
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
            var selected = _commitSelection?.GetCommit(_state);
            var options = GetObjectOptions(_state);
            var objects = ObjectLayout.Create(_history, SelectObjects(_state, options, selected), _reader.ReadTree);
            // The selected object can disappear, e.g. because its folder was collapsed.
            if (_selection is ObjectViewSelection item && !objects.Nodes.Any(item.Matches)) _selection = _commitSelection;
            ContentChanged?.Invoke(new GraphContent(
                _state, _history, objects, _selection, selected,
                selected is { } start ? Ancestry.Find(_state, start) : ImmutableHashSet<ObjectId>.Empty, _tracking,
                selected is { } lost && _state.UnreachableCommits.Contains(lost) ? LostCommit.Find(_state, lost) : null, _events, _files, _view,
                options, _pinnedCommits));
        }
    }

    private ObjectOptions GetObjectOptions(RepositoryState state) =>
        !_objects.ShowObjects ? new ObjectOptions() : _objects with { ShowAll = _objects.ShowAll && state.IsComplete && state.ObjectCount <= ObjectOptions.MaxObjects };

    private ObjectSelection SelectObjects(RepositoryState state, ObjectOptions options, ObjectId? selected)
    {
        if (!options.ShowObjects) return new ObjectSelection();
        var commits = options.ShowAll ? [.. state.Commits.Keys] : _pinnedCommits.ToImmutableHashSet();
        if (selected is { } id) commits = commits.Add(id);
        return new ObjectSelection
        {
            Commits = commits,
            ComparedCommits = _pinnedCommits,
            ExpandedTrees = _expandedTrees,
            CollapsedTrees = options.ShowAll ? _collapsedTrees : null,
            Tags = state.Refs.Where(r => r.IsAnnotatedTag && r.Peeled is { } commit && commits.Contains(commit))
                .Select(r => (Commit: r.Peeled!.Value, Tag: FindInnerTag(r.Target!.Value, r.Peeled.Value))).ToLookup(pair => pair.Commit, pair => pair.Tag),
            Index = options.ShowIndex && state.Index is { } index && _files is { } files ? IndexSummary.Create(index, files, _isIndexExpanded) : null,
            Dangling = options.ShowDangling ? FindDanglingObjects(state) : ImmutableDictionary<ObjectId, ObjectType>.Empty,
            AreBelowHistory = _view.IsHorizontal
        };
    }

    /// <summary>A tag can refer to another tag. Only the last one refers to the commit itself.</summary>
    private ObjectId FindInnerTag(ObjectId id, ObjectId commit)
    {
        const int maxDepth = 20;
        for (var depth = 0; depth < maxDepth && _reader.ReadTag(id) is { } tag && tag.Target != commit; depth++) id = tag.Target;
        return id;
    }

    private ImmutableDictionary<ObjectId, ObjectType> FindDanglingObjects(RepositoryState state)
    {
        // Searching them takes time and is not necessary if only the selection has changed.
        if (_dangling is var (known, objects) && ReferenceEquals(known, state)) return objects;
        try
        {
            var found = _reader.FindDanglingObjects(state);
            _dangling = (state, found);
            return found;
        }
        catch (RepositoryException)
        {
            // The monitor notices the cause as well and reports it.
            return ImmutableDictionary<ObjectId, ObjectType>.Empty;
        }
    }

    public ValueTask DisposeAsync() => _monitor.DisposeAsync();
}
