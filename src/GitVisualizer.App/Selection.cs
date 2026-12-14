using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>The element whose details are displayed.</summary>
public abstract record Selection
{
    /// <summary>False if the element does not exist any more.</summary>
    public abstract bool IsValid(RepositoryState state);

    /// <summary>The selected commit or the commit a selected ref points to.</summary>
    public abstract ObjectId? GetCommit(RepositoryState state);
}

public sealed record CommitSelection(ObjectId Id) : Selection
{
    public override bool IsValid(RepositoryState state) => state.Commits.ContainsKey(Id);
    public override ObjectId? GetCommit(RepositoryState state) => Id;
}

/// <param name="Name">Full name of the ref.</param>
public sealed record RefSelection(string Name) : Selection
{
    public override bool IsValid(RepositoryState state) => Find(state) is not null;
    public override ObjectId? GetCommit(RepositoryState state) => Find(state)?.Peeled;
    public Ref? Find(RepositoryState state) => state.Refs.FirstOrDefault(r => r.Name == Name);
}

/// <param name="Worktree">Null for HEAD of the opened worktree.</param>
public sealed record HeadSelection(string? Worktree) : Selection
{
    public override bool IsValid(RepositoryState state) => Find(state) is not null;
    public override ObjectId? GetCommit(RepositoryState state) => Find(state)?.Target;

    public Head? Find(RepositoryState state) =>
        Worktree is null ? state.Head : state.OtherWorktrees.FirstOrDefault(other => other.Worktree == Worktree)?.Head;
}

/// <summary>An element of the object view. It only exists as long as it is displayed.</summary>
public abstract record ObjectViewSelection : Selection
{
    public abstract bool Matches(ObjectNode node);

    // Whether the element is displayed is decided by the session.
    public override bool IsValid(RepositoryState state) => true;
    public override ObjectId? GetCommit(RepositoryState state) => null;

    public static ObjectViewSelection Create(ObjectNode node) => node.Id is { } id ? new ObjectItemSelection(id) : new IndexSelection();
}

public sealed record ObjectItemSelection(ObjectId Id) : ObjectViewSelection
{
    public override bool Matches(ObjectNode node) => node.Id == Id;
}

/// <summary>The index or the files that are summarized there.</summary>
public sealed record IndexSelection : ObjectViewSelection
{
    public override bool Matches(ObjectNode node) => node.Kind == ObjectNodeKind.Index;
}
