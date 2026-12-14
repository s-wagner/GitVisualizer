using System.Collections.Immutable;

namespace GitVisualizer.Core;

public enum ObjectType { Commit = 1, Tree = 2, Blob = 3, Tag = 4 }

/// <summary>Name, e-mail address and point in time as recorded in commits and tags.</summary>
public sealed record Signature(string Name, string Email, DateTimeOffset When);

public sealed record Commit(
    ObjectId Id,
    ObjectId Tree,
    ImmutableArray<ObjectId> Parents,
    Signature Author,
    Signature Committer,
    string Message)
{
    public string Subject
    {
        get
        {
            var end = Message.IndexOf('\n');
            return end < 0 ? Message : Message[..end];
        }
    }
}

public sealed record TreeEntry(string Name, ObjectId Id, int Mode)
{
    public bool IsTree => (Mode & 0xF000) == 0x4000;

    /// <summary>The entry refers to a commit of another repository.</summary>
    public bool IsSubmodule => (Mode & 0xF000) == 0xE000;
}

public sealed record Tree(ObjectId Id, ImmutableArray<TreeEntry> Entries);

public sealed record TagObject(ObjectId Id, ObjectId Target, ObjectType TargetType, string Name, Signature? Tagger, string Message);

public enum RefKind { Branch, RemoteBranch, Tag, Stash, Other }

/// <param name="Name">Full name, e.g. refs/heads/main.</param>
/// <param name="Target">Object the ref finally points to, null if it does not exist.</param>
/// <param name="SymbolicTarget">Name of another ref if this ref is symbolic.</param>
/// <param name="Peeled">Target after following annotated tags.</param>
public sealed record Ref(string Name, ObjectId? Target, string? SymbolicTarget, ObjectId? Peeled)
{
    private static readonly (string Prefix, RefKind Kind)[] Prefixes =
        [("refs/heads/", RefKind.Branch), ("refs/remotes/", RefKind.RemoteBranch), ("refs/tags/", RefKind.Tag)];

    public RefKind Kind => Name == "refs/stash" ? RefKind.Stash : Split(Name).Kind;

    /// <summary>Name without the prefix that expresses the kind.</summary>
    public string ShortName => GetShortName(Name);

    public bool IsAnnotatedTag => Kind == RefKind.Tag && Target != Peeled;

    public static string GetShortName(string name) => name[Split(name).Length..];

    private static (RefKind Kind, int Length) Split(string name)
    {
        foreach (var (prefix, kind) in Prefixes)
            if (name.StartsWith(prefix, StringComparison.Ordinal)) return (kind, prefix.Length);
        return (RefKind.Other, name.StartsWith("refs/", StringComparison.Ordinal) ? 5 : 0);
    }
}

/// <param name="Branch">Full name of the current branch, null if HEAD is detached.</param>
/// <param name="Target">Commit HEAD refers to, null if the branch does not exist yet.</param>
public sealed record Head(string? Branch, ObjectId? Target)
{
    public bool IsDetached => Branch is null;
}

public sealed record WorktreeHead(string Worktree, Head Head);

/// <summary>Recorded movement of a ref. Git keeps these entries for a limited time and only in the repository where it happened.</summary>
/// <param name="RefName">Full name of the ref. HEAD of another worktree is called worktrees/name/HEAD or main-worktree/HEAD.</param>
/// <param name="Old">Null if the ref was created.</param>
/// <param name="New">Null if the ref was deleted.</param>
/// <param name="Message">Operation and details, e.g. "reset: moving to HEAD~1".</param>
public sealed record LogEntry(string RefName, ObjectId? Old, ObjectId? New, DateTimeOffset When, string Message);

/// <param name="Stage">0 for normal entries, 1 to 3 for the sides of a conflict.</param>
public sealed record IndexEntry(string Path, ObjectId Id, int Mode, int Stage, bool IntentToAdd);

[Flags]
public enum RepositoryOperations { None = 0, Merge = 1, CherryPick = 2, Revert = 4, Rebase = 8, ApplyMailbox = 16, Bisect = 32 }

/// <summary>Immutable snapshot of everything that is displayed.</summary>
public sealed record RepositoryState
{
    public required Head Head { get; init; }

    /// <summary>All refs sorted by name.</summary>
    public required ImmutableArray<Ref> Refs { get; init; }

    /// <summary>Full name of the upstream for every local branch that has one. The upstream does not have to exist.</summary>
    public required ImmutableDictionary<string, string> Upstreams { get; init; }

    /// <summary>Stash entries, the newest first.</summary>
    public required ImmutableArray<ObjectId> Stashes { get; init; }

    public required ImmutableArray<WorktreeHead> OtherWorktrees { get; init; }

    /// <summary>The reflog. The entries of a ref are in the order in which they were written.</summary>
    public required ImmutableArray<LogEntry> Log { get; init; }

    /// <summary>False if unreachable commits were not searched yet.</summary>
    public required bool IsComplete { get; init; }

    /// <summary>All commits in the object store, including unreachable ones.</summary>
    public required ImmutableDictionary<ObjectId, Commit> Commits { get; init; }

    public required ImmutableHashSet<ObjectId> UnreachableCommits { get; init; }

    /// <summary>Referenced commits that are not in the object store.</summary>
    public required ImmutableHashSet<ObjectId> MissingCommits { get; init; }

    /// <summary>Commits whose parents were cut off by a shallow clone.</summary>
    public required ImmutableHashSet<ObjectId> ShallowCommits { get; init; }

    /// <summary>Entries sorted by path and stage, null if the repository has no index to show.</summary>
    public required ImmutableArray<IndexEntry>? Index { get; init; }

    /// <summary>Reason why the index cannot be used. Null if it can be used or if the repository has none.</summary>
    public required string? IndexProblem { get; init; }

    public required RepositoryOperations Operations { get; init; }

    /// <summary>Number of objects of any type, used to notice new or removed objects.</summary>
    public required int ObjectCount { get; init; }

    /// <summary>Readable descriptions of data that could not be interpreted.</summary>
    public required ImmutableArray<string> Problems { get; init; }

    public bool HasSameContentAs(RepositoryState other) =>
        Head == other.Head
        && IsComplete == other.IsComplete
        && Operations == other.Operations
        && ObjectCount == other.ObjectCount
        && Refs.SequenceEqual(other.Refs)
        && Upstreams.Count == other.Upstreams.Count
        && Upstreams.All(pair => other.Upstreams.GetValueOrDefault(pair.Key) == pair.Value)
        && Stashes.SequenceEqual(other.Stashes)
        && OtherWorktrees.SequenceEqual(other.OtherWorktrees)
        && Log.SequenceEqual(other.Log)
        && Problems.SequenceEqual(other.Problems)
        && IndexProblem == other.IndexProblem
        && Index.HasValue == other.Index.HasValue
        && (Index is not { } index || index.SequenceEqual(other.Index!.Value))
        && Commits.Count == other.Commits.Count
        && Commits.Keys.All(other.Commits.ContainsKey)
        && UnreachableCommits.SetEquals(other.UnreachableCommits)
        && MissingCommits.SetEquals(other.MissingCommits)
        && ShallowCommits.SetEquals(other.ShallowCommits);
}

/// <summary>Read-only access to one repository. Implementations are thread-safe.</summary>
public interface IRepositoryReader
{
    /// <summary>Directories whose changes can affect the state.</summary>
    ImmutableArray<string> WatchedDirectories { get; }

    RepositoryState ReadState(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads everything except unreachable commits. This is much faster for the first time,
    /// because finding them requires to open every single object.
    /// </summary>
    RepositoryState ReadReachableState(CancellationToken cancellationToken = default);

    /// <summary>Returns null if the object is missing or unreadable.</summary>
    Tree? ReadTree(ObjectId id);

    /// <summary>Returns null if the object is missing or unreadable.</summary>
    TagObject? ReadTag(ObjectId id);

    /// <summary>Returns null if the object is missing or unreadable.</summary>
    ObjectContent? ReadContent(ObjectId id);

    /// <summary>
    /// Objects that belong neither to a commit, a ref nor the index,
    /// e.g. blobs of a file that was staged, changed and staged again.
    /// </summary>
    ImmutableDictionary<ObjectId, ObjectType> FindDanglingObjects(RepositoryState state);
}

/// <summary>The repository cannot be opened or read. The message is meant for the user.</summary>
public class RepositoryException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The path exists but does not belong to a Git repository.</summary>
public sealed class NotARepositoryException(string path)
    : RepositoryException($"'{path}' is not inside a Git repository. Run 'git init' there first or choose another folder.");

/// <summary>The repository uses a format that is not supported.</summary>
public sealed class UnsupportedFormatException(string format)
    : RepositoryException($"This repository uses an unsupported format: {format}.");

/// <summary>The opened repository was deleted or moved.</summary>
public sealed class RepositoryGoneException(string path)
    : RepositoryException($"The repository '{path}' no longer exists.");
