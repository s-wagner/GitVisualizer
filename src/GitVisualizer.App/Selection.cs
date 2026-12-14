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
