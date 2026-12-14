using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using GitVisualizer.Core;

[assembly: InternalsVisibleTo("GitVisualizer.Tests")]

namespace GitVisualizer.Git;

/// <summary>Reads the data in the Git directory directly, without running Git.</summary>
public sealed class GitRepositoryReader : IRepositoryReader
{
    private const int MaxAttempts = 5;
    private const int RetryDelayMilliseconds = 10;
    private const int MaxTagChain = 20;
    private const int MaxCachedTrees = 10_000;
    private const int MaxPreloadedCommits = 20_000;
    private const int MaxPreloadedSize = 1 << 16;

    private readonly RepositoryLocation _location;
    private readonly IRefStore _refStore;
    private readonly ObjectDatabase _objects;
    private readonly Lock _lock = new();

    // Objects never change, so they are kept between two reads.
    private ImmutableDictionary<ObjectId, Commit> _commits = ImmutableDictionary<ObjectId, Commit>.Empty;
    private readonly Dictionary<ObjectId, TagObject> _tags = [];
    private readonly Dictionary<ObjectId, Tree> _trees = [];

    private GitRepositoryReader(RepositoryLocation location)
    {
        _location = location;
        _refStore = location.UsesReftable ? new ReftableRefStore(location) : new FileRefStore(location);
        _objects = new ObjectDatabase(Path.Combine(location.CommonDirectory, "objects"), location.HashLength);
    }

    /// <summary>Opens the repository that contains the given directory.</summary>
    /// <exception cref="RepositoryException">There is no repository or it cannot be read.</exception>
    public static GitRepositoryReader Open(string path) => new(RepositoryLocation.Find(path));

    /// <summary>Working directory or, for bare repositories, the repository itself.</summary>
    public string RootDirectory => _location.RootDirectory;

    public ImmutableArray<string> WatchedDirectories =>
        _location.IsLinkedWorktree && !IsInside(_location.GitDirectory, _location.CommonDirectory)
            ? [_location.CommonDirectory, _location.GitDirectory]
            : [_location.CommonDirectory];

    private static bool IsInside(string path, string directory) =>
        path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>
    /// Checks without reading the content whether the directory is still the root of a repository.
    /// </summary>
    public static bool IsRepository(string rootDirectory)
    {
        try
        {
            return RepositoryLocation.Find(rootDirectory).RootDirectory == rootDirectory;
        }
        catch (RepositoryException)
        {
            return false;
        }
    }

    public RepositoryState ReadState(CancellationToken cancellationToken = default) => ReadState(onlyReachable: false, cancellationToken);

    public RepositoryState ReadReachableState(CancellationToken cancellationToken = default) => ReadState(onlyReachable: true, cancellationToken);

    private RepositoryState ReadState(bool onlyReachable, CancellationToken cancellationToken)
    {
        try
        {
            lock (_lock)
            {
                for (var attempt = 1; attempt <= MaxAttempts; attempt++)
                {
                    try
                    {
                        var problems = new List<string>();
                        var roots = ReadRoots(problems);
                        var state = CreateState(roots, problems, onlyReachable, cancellationToken);
                        // A change in the meantime could have led to a mixture of two states.
                        if (ReadRoots([]).Fingerprint == roots.Fingerprint) return state;
                    }
                    catch (Exception e) when (attempt < MaxAttempts && e is IOException or UnauthorizedAccessException && Exists())
                    {
                        // Windows denies access to files that are just being deleted.
                        Thread.Sleep(RetryDelayMilliseconds);
                    }
                }
            }
            throw new RepositoryException("The repository is changing too fast to be read.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CorruptDataException)
        {
            if (!Exists()) throw new RepositoryGoneException(RootDirectory);
            throw new RepositoryException($"The repository cannot be read: {e.Message}", e);
        }
    }

    private bool Exists()
    {
        try
        {
            return _location.StillExists();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Everything that can change, in contrast to objects.</summary>
    private sealed record Roots(
        Dictionary<string, StoredRef> Refs,
        ImmutableDictionary<string, string> Upstreams,
        List<ObjectId> Stashes,
        List<(string Name, StoredRef Head)> OtherHeads,
        byte[]? Index,
        ImmutableHashSet<ObjectId> Shallow,
        RepositoryOperations Operations,
        string Fingerprint);

    private Roots ReadRoots(ICollection<string> problems)
    {
        var refs = _refStore.ReadRefs(problems);
        // Without HEAD the directory is not a repository any more.
        if (!refs.ContainsKey("HEAD") && !_location.StillExists()) throw new RepositoryGoneException(RootDirectory);

        var config = GitConfig.Parse(GitFiles.TryReadText(Path.Combine(_location.CommonDirectory, "config")) ?? "");
        var upstreams = UpstreamParser.Parse(config, refs.Keys);
        var stashes = _refStore.ReadStashes();
        if (stashes.Count == 0 && refs.GetValueOrDefault("refs/stash")?.Id is { } stash) stashes.Add(stash);
        var otherHeads = ReadOtherHeads();
        var index = _location.HasIndex ? GitFiles.TryReadAllBytes(Path.Combine(_location.GitDirectory, "index")) : null;
        var shallow = (GitFiles.TryReadText(Path.Combine(_location.CommonDirectory, "shallow")) ?? "")
            .Split('\n').Where(line => ObjectId.TryParse(line.AsSpan().Trim(), out _)).Select(line => ObjectId.Parse(line.Trim()))
            .ToImmutableHashSet();
        var operations = ReadOperations(refs);
        var packs = _objects.Refresh(problems);

        var fingerprint = string.Join('\n',
            [
                .. refs.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.ToString()),
                .. upstreams.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.ToString()),
                .. stashes.Select(id => id.ToString()),
                .. otherHeads.Select(head => head.ToString()),
                index is null ? "" : Convert.ToHexString(SHA256.HashData(index)),
                operations.ToString(),
                packs
            ]);
        return new Roots(refs, upstreams, stashes, otherHeads, index, shallow, operations, fingerprint);
    }

    private List<(string, StoredRef)> ReadOtherHeads()
    {
        var result = new List<(string, StoredRef)>();
        foreach (var (gitDirectory, _) in _location.ListWorktrees().Skip(1))
            if (_refStore.ReadHead(gitDirectory) is { } head)
                result.Add((gitDirectory == _location.CommonDirectory ? "main worktree" : Path.GetFileName(gitDirectory), head));
        return result;
    }

    private RepositoryOperations ReadOperations(Dictionary<string, StoredRef> refs)
    {
        var result = RepositoryOperations.None;
        Add("MERGE_HEAD", RepositoryOperations.Merge);
        Add("CHERRY_PICK_HEAD", RepositoryOperations.CherryPick);
        Add("REVERT_HEAD", RepositoryOperations.Revert);
        Add("rebase-merge", RepositoryOperations.Rebase);
        if (Directory.Exists(Path.Combine(_location.GitDirectory, "rebase-apply")))
            Add("rebase-apply/applying", RepositoryOperations.ApplyMailbox, otherwise: RepositoryOperations.Rebase);
        Add("BISECT_LOG", RepositoryOperations.Bisect);
        return result;

        // With reftable some of these names are refs instead of files.
        void Add(string name, RepositoryOperations operation, RepositoryOperations otherwise = RepositoryOperations.None) =>
            result |= refs.ContainsKey(name) || Path.Exists(Path.Combine(_location.GitDirectory, name)) ? operation : otherwise;
    }

    private RepositoryState CreateState(Roots roots, List<string> problems, bool onlyReachable, CancellationToken cancellationToken)
    {
        using var session = new ReadSession();
        var objects = onlyReachable ? null : _objects.ListObjects(session, problems, cancellationToken);
        var commits = objects is null ? ImmutableDictionary<ObjectId, Commit>.Empty : ReadCommits(session, objects, problems, cancellationToken);
        var log = _refStore.ReadLog();
        if (objects is null) PreloadCommits(log, cancellationToken);
        Func<ObjectId, ObjectType?> getType = objects is null
            ? id => _objects.ReadType(session, id, problems)
            : id => objects.TryGetValue(id, out var type) ? type : null;

        var refs = roots.Refs
            .Where(pair => pair.Key.StartsWith("refs/", StringComparison.Ordinal))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair =>
            {
                var target = Resolve(pair.Value, roots.Refs);
                return new Ref(pair.Key, target, pair.Value.SymbolicTarget, Peel(session, target, getType, problems));
            })
            .ToImmutableArray();
        var head = CreateHead(roots.Refs.GetValueOrDefault("HEAD"), roots.Refs);
        var otherHeads = roots.OtherHeads.Select(other => new WorktreeHead(other.Name, CreateHead(other.Head, roots.Refs))).ToImmutableArray();

        var commitRoots = refs.Select(r => r.Peeled)
            .Append(head.Target)
            .Concat(otherHeads.Select(other => other.Head.Target))
            .Concat(roots.Stashes.Select(id => (ObjectId?)id))
            .OfType<ObjectId>()
            .Where(id => getType(id) is null or ObjectType.Commit)
            .ToList();
        commits = AddOverlookedCommits(session, commitRoots, commits, roots.Shallow, problems, cancellationToken);
        var reachable = Ancestry.Find(commitRoots, commits, roots.Shallow);
        var unreachable = commits.Keys.Where(id => !reachable.Contains(id)).ToImmutableHashSet();
        var missing = FindMissing(commits, commitRoots, roots.Shallow);

        var (index, indexProblem) = ReadIndex(roots.Index, problems);

        return new RepositoryState
        {
            Head = head,
            Refs = refs,
            Upstreams = roots.Upstreams,
            Stashes = [.. roots.Stashes],
            IsComplete = !onlyReachable,
            OtherWorktrees = otherHeads,
            Log = [.. log],
            Commits = commits,
            UnreachableCommits = unreachable,
            MissingCommits = missing,
            ShallowCommits = roots.Shallow.Intersect(commits.Keys),
            Index = index,
            IndexProblem = indexProblem,
            Operations = roots.Operations,
            ObjectCount = objects?.Count ?? 0,
            Problems = [.. problems.Distinct()]
        };
    }

    private static ImmutableHashSet<ObjectId> FindMissing(
        ImmutableDictionary<ObjectId, Commit> commits, List<ObjectId> roots, ImmutableHashSet<ObjectId> shallow) =>
        commits.Values.Where(commit => !shallow.Contains(commit.Id)).SelectMany(commit => commit.Parents)
            .Concat(roots).Where(id => !commits.ContainsKey(id)).ToImmutableHashSet();

    /// <summary>
    /// A parent is only known after its child was read, so the history cannot be read in parallel. The reflog
    /// however contains most commits that were created in this repository, and these are stored as single files.
    /// </summary>
    private void PreloadCommits(List<LogEntry> log, CancellationToken cancellationToken)
    {
        var ids = log.Select(entry => entry.New).OfType<ObjectId>().Distinct().Where(id => !_commits.ContainsKey(id)).Take(MaxPreloadedCommits);
        var commits = _commits.ToBuilder();
        foreach (var (id, content) in _objects.ReadLooseObjects(ids, MaxPreloadedSize, cancellationToken))
        {
            if (content.Type != ObjectType.Commit) continue;
            try
            {
                commits[id] = ObjectParser.ParseCommit(id, content.Data);
            }
            catch (CorruptDataException)
            {
                // The commit is read again if it is really needed. Only then the reason matters.
            }
        }
        _commits = commits.ToImmutable();
    }

    /// <summary>
    /// Listing the objects takes some time. If Git writes or packs objects meanwhile, the list can contain a commit
    /// without its parents. They are therefore searched directly before they are regarded as missing.
    /// Without any commits, this reads the complete reachable history.
    /// </summary>
    private ImmutableDictionary<ObjectId, Commit> AddOverlookedCommits(
        ReadSession session, List<ObjectId> roots, ImmutableDictionary<ObjectId, Commit> commits,
        ImmutableHashSet<ObjectId> shallow, List<string> problems, CancellationToken cancellationToken)
    {
        var result = commits.ToBuilder();
        var searched = new HashSet<ObjectId>();
        var pending = new Stack<ObjectId>(FindMissing(commits, roots, shallow));
        while (pending.TryPop(out var id))
        {
            if (result.ContainsKey(id) || !searched.Add(id)) continue;
            cancellationToken.ThrowIfCancellationRequested();
            // Only commits that were just preloaded are known here, all others are already part of the result.
            var commit = _commits.GetValueOrDefault(id) ?? Read(session, id, ObjectType.Commit, ObjectParser.ParseCommit, problems);
            if (commit is null) continue;
            result.Add(id, commit);
            if (shallow.Contains(id)) continue;
            foreach (var parent in commit.Parents) pending.Push(parent);
        }
        return _commits = result.ToImmutable();
    }

    private (ImmutableArray<IndexEntry>? Index, string? Problem) ReadIndex(byte[]? data, List<string> problems)
    {
        if (!_location.HasIndex) return (null, null);
        if (data is null) return ([], null);
        try
        {
            return (IndexParser.Parse(data, _location.HashLength), null);
        }
        catch (CorruptDataException e)
        {
            problems.Add($"index: {e.Message}");
            return (null, e.Message);
        }
    }

    private ImmutableDictionary<ObjectId, Commit> ReadCommits(
        ReadSession session, Dictionary<ObjectId, ObjectType> objects, List<string> problems, CancellationToken cancellationToken)
    {
        var commits = _commits.ToBuilder();
        commits.RemoveRange(_commits.Keys.Where(id => !objects.ContainsKey(id)));
        foreach (var (id, type) in objects)
        {
            if (type != ObjectType.Commit || commits.ContainsKey(id)) continue;
            cancellationToken.ThrowIfCancellationRequested();
            if (Read(session, id, ObjectType.Commit, ObjectParser.ParseCommit, problems) is { } commit) commits.Add(id, commit);
        }
        return _commits = commits.ToImmutable();
    }

    /// <summary>Returns null and records the reason if the object cannot be used.</summary>
    private T? Read<T>(ReadSession session, ObjectId id, ObjectType type, Func<ObjectId, byte[], T> parse, ICollection<string> problems)
        where T : class
    {
        try
        {
            if (_objects.Read(session, id) is not { } content) return null;
            if (content.Type != type) throw new CorruptDataException($"Expected a {type}, but found a {content.Type}.");
            return parse(id, content.Data);
        }
        catch (Exception e) when (e is CorruptDataException or ObjectTooLargeException)
        {
            problems.Add($"Object {id}: {e.Message}");
            return null;
        }
    }

    private static Head CreateHead(StoredRef? stored, Dictionary<string, StoredRef> refs) =>
        stored is null ? new Head(null, null) : new Head(stored.SymbolicTarget, Resolve(stored, refs));

    /// <summary>Symbolic refs are looked up by name only, so they can never lead to a file outside of the repository.</summary>
    private static ObjectId? Resolve(StoredRef stored, Dictionary<string, StoredRef> refs)
    {
        for (var depth = 0; depth < 5; depth++)
        {
            if (stored.SymbolicTarget is not { } name) return stored.Id;
            if (!refs.TryGetValue(name, out var next)) return null;
            stored = next;
        }
        return null;
    }

    private ObjectId? Peel(ReadSession session, ObjectId? target, Func<ObjectId, ObjectType?> getType, ICollection<string> problems)
    {
        for (var depth = 0; depth < MaxTagChain; depth++)
        {
            if (target is not { } id || getType(id) != ObjectType.Tag) return target;
            if (ReadTag(session, id, problems) is not { } tag) return null;
            target = tag.Target;
        }
        return null;
    }

    private TagObject? ReadTag(ReadSession session, ObjectId id, ICollection<string> problems)
    {
        if (_tags.TryGetValue(id, out var tag)) return tag;
        tag = Read(session, id, ObjectType.Tag, ObjectParser.ParseTag, problems);
        if (tag is not null) _tags[id] = tag;
        return tag;
    }

    public TagObject? ReadTag(ObjectId id)
    {
        lock (_lock)
        {
            using var session = new ReadSession();
            try
            {
                return ReadTag(session, id, []);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    public ObjectContent? ReadContent(ObjectId id)
    {
        lock (_lock)
        {
            using var session = new ReadSession();
            try
            {
                if (_objects.Read(session, id) is not var (type, data)) return null;
                return type == ObjectType.Tree ? ObjectContent.Create(ObjectParser.ParseTree(id, data), data.Length) : ObjectContent.Create(type, data);
            }
            catch (ObjectTooLargeException e)
            {
                return new ObjectContent(_objects.ReadType(session, id, []) ?? ObjectType.Blob, e.Size, ContentKind.TooLarge, null, false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CorruptDataException)
            {
                return null;
            }
        }
    }

    public Tree? ReadTree(ObjectId id)
    {
        lock (_lock)
        {
            using var session = new ReadSession();
            return ReadTree(session, id);
        }
    }

    private Tree? ReadTree(ReadSession session, ObjectId id)
    {
        if (_trees.TryGetValue(id, out var tree)) return tree;
        try
        {
            tree = Read(session, id, ObjectType.Tree, ObjectParser.ParseTree, []);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (tree is null) return null;
        if (_trees.Count >= MaxCachedTrees) _trees.Clear();
        return _trees[id] = tree;
    }

    public ImmutableDictionary<ObjectId, ObjectType> FindDanglingObjects(RepositoryState state)
    {
        try
        {
            lock (_lock)
            {
                using var session = new ReadSession();
                var objects = _objects.ListObjects(session, [], CancellationToken.None);
                var pending = new Stack<ObjectId>(
                [
                    .. state.Commits.Values.Select(commit => commit.Tree),
                    .. state.Refs.Select(r => r.Target).OfType<ObjectId>(),
                    .. state.Index?.Select(entry => entry.Id) ?? []
                ]);
                var used = new HashSet<ObjectId>();
                while (pending.TryPop(out var id))
                {
                    if (!used.Add(id) || !objects.TryGetValue(id, out var type)) continue;
                    if (type == ObjectType.Tag && ReadTag(session, id, []) is { } tag) pending.Push(tag.Target);
                    if (type != ObjectType.Tree || ReadTree(session, id) is not { } tree) continue;
                    foreach (var entry in tree.Entries)
                        if (!entry.IsSubmodule) pending.Push(entry.Id);
                }
                return objects.Where(pair => pair.Value != ObjectType.Commit && !used.Contains(pair.Key)).ToImmutableDictionary();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CorruptDataException)
        {
            throw new RepositoryException($"The objects cannot be read: {e.Message}", e);
        }
    }

    /// <summary>Returns type and content of an object or null if it does not exist.</summary>
    internal (ObjectType Type, byte[] Data)? ReadObject(ObjectId id)
    {
        lock (_lock)
        {
            using var session = new ReadSession();
            return _objects.Read(session, id);
        }
    }
}
