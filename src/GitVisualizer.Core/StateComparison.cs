using System.Collections.Immutable;

namespace GitVisualizer.Core;

public enum EventKind
{
    NewCommit, MergeCommit, FastForward, BranchMoved, BranchMovedBack, CommitReplaced, Rebased,
    BranchCreated, BranchDeleted, BranchRenamed, HeadSwitched, HeadDetached,
    RemoteUpdated, UpstreamChanged, TagChanged, StashAdded, StashRemoved, OtherRefChanged, WorktreeChanged,
    OperationStarted, OperationEnded, Staged, Unstaged, Conflict, ConflictResolved,
    ReachabilityChanged, ObjectsRemoved, Damaged
}

/// <summary>An observed change in plain words.</summary>
/// <param name="Commits">Affected commits. They can be removed later.</param>
/// <param name="Refs">Full names of affected refs, including HEAD.</param>
public sealed record RepositoryEvent(DateTimeOffset When, EventKind Kind, string Text, ImmutableArray<ObjectId> Commits, ImmutableArray<string> Refs);

/// <summary>
/// Describes the difference between two states. The text contains the observed effect.
/// A cause is only added if the reflog contains it.
/// </summary>
public sealed class StateComparison
{
    private const int MaxRefsOfOneKind = 5;
    private const int MaxFiles = 3;

    private static readonly (RepositoryOperations Operation, string Name)[] OperationNames =
    [
        (RepositoryOperations.Merge, "merge"), (RepositoryOperations.Rebase, "rebase"), (RepositoryOperations.CherryPick, "cherry-pick"),
        (RepositoryOperations.Revert, "revert"), (RepositoryOperations.ApplyMailbox, "patch series"), (RepositoryOperations.Bisect, "bisect")
    ];

    private readonly RepositoryState _before;
    private readonly RepositoryState _after;
    private readonly DateTimeOffset _when;
    private readonly List<RepositoryEvent> _events = [];
    private readonly Dictionary<ObjectId, HashSet<ObjectId>> _ancestors = [];

    // Every commit is only mentioned by the first event it belongs to.
    private readonly HashSet<ObjectId> _added;
    private readonly HashSet<ObjectId> _lost;
    private readonly HashSet<ObjectId> _found;

    private StateComparison(RepositoryState before, RepositoryState after, DateTimeOffset when)
    {
        _before = before;
        _after = after;
        _when = when;
        _added = after.Commits.Keys.Where(id => !before.Commits.ContainsKey(id)).ToHashSet();
        _lost = after.UnreachableCommits.Where(id => before.Commits.ContainsKey(id) && !before.UnreachableCommits.Contains(id)).ToHashSet();
        _found = before.UnreachableCommits.Where(id => after.Commits.ContainsKey(id) && !after.UnreachableCommits.Contains(id)).ToHashSet();
    }

    /// <summary>Both states have to be complete, otherwise it is unknown which commits are new.</summary>
    /// <param name="readTree">Returns null if the tree is missing.</param>
    public static ImmutableArray<RepositoryEvent> Compare(
        RepositoryState before, RepositoryState after, Func<ObjectId, Tree?> readTree, DateTimeOffset when)
    {
        if (!before.IsComplete || !after.IsComplete) throw new ArgumentException("Both states have to be complete.");
        var comparison = new StateComparison(before, after, when);
        comparison.CompareRefs();
        comparison.CompareStashes();
        comparison.CompareHead();
        comparison.CompareWorktrees();
        comparison.CompareUpstreams();
        comparison.CompareOperations();
        foreach (var (kind, text) in IndexComparison.Compare(before, after, readTree, MaxFiles)) comparison.Add(kind, text, [], []);
        comparison.AddRemainingCommits();
        comparison.CompareObjects();
        return [.. comparison._events];
    }

    private void Add(EventKind kind, string text, IEnumerable<ObjectId?> commits, IEnumerable<string> refs) =>
        _events.Add(new RepositoryEvent(_when, kind, text, [.. commits.OfType<ObjectId>().Distinct()], [.. refs]));

    private static string Count(int number, string noun) => number == 1 ? $"1 {noun}" : $"{number} {noun}s";

    /// <summary>All commits that can be reached, even if they only exist in one of the states.</summary>
    private HashSet<ObjectId> GetAncestors(ObjectId id)
    {
        if (_ancestors.TryGetValue(id, out var result)) return result;
        var state = _after.Commits.ContainsKey(id) ? _after : _before;
        return _ancestors[id] = Ancestry.Find(state, id);
    }

    /// <summary>Removes the commits that belong to the given ones from the set and returns them.</summary>
    private static List<ObjectId> Take(HashSet<ObjectId> remaining, HashSet<ObjectId> selected)
    {
        var result = remaining.Where(selected.Contains).ToList();
        remaining.ExceptWith(result);
        return result;
    }

    /// <summary>Sentences about the commits that are involved in the movement of a ref.</summary>
    /// <param name="Introduction">Text about new commits, which comes first.</param>
    /// <param name="Consequence">Text about commits that became reachable or unreachable, which comes last.</param>
    private sealed record Involved(string Introduction, string Consequence, List<ObjectId> Added, List<ObjectId> All);

    private Involved TakeInvolved(ObjectId? oldId, ObjectId? newId)
    {
        var added = newId is { } to ? Take(_added, GetAncestors(to)) : [];
        var found = newId is { } target ? Take(_found, GetAncestors(target)) : [];
        var lost = oldId is { } from ? Take(_lost, GetAncestors(from)) : [];
        var introduction = added switch
        {
            [] => "",
            [var id] when id == newId && _after.Commits[id].Parents.Length > 1 => $"New merge commit {id.ToShortString()} with {_after.Commits[id].Parents.Length} parents. ",
            [var id] => $"New commit {id.ToShortString()}. ",
            _ => $"{added.Count} new commits. "
        };
        var consequence = (found.Count > 0 ? $" {Count(found.Count, "commit")} {(found.Count == 1 ? "is" : "are")} reachable again." : "")
            + (lost.Count > 0 ? $" {Count(lost.Count, "commit")} became unreachable." : "");
        return new Involved(introduction, consequence, added, [.. added, .. found, .. lost]);
    }

    private void CompareRefs()
    {
        var before = GetRefs(_before);
        var after = GetRefs(_after);
        var changes = before.Keys.Union(after.Keys)
            .Select(name => (Name: name, Old: before.GetValueOrDefault(name), New: after.GetValueOrDefault(name)))
            .Where(change => change.Old?.Target != change.New?.Target)
            .OrderBy(change => change.Name == _after.Head.Branch ? 0 : 1).ThenBy(change => change.Name, StringComparer.Ordinal)
            .GroupBy(change => (change.New ?? change.Old)!.Kind).OrderBy(group => group.Key);
        foreach (var group in changes)
        {
            var remaining = group.ToList();
            if (group.Key == RefKind.Branch)
            {
                foreach (var (oldName, newName) in FindRenamedBranches(before, after))
                {
                    remaining.RemoveAll(change => change.Name == oldName || change.Name == newName);
                    Add(EventKind.BranchRenamed, $"Branch {Ref.GetShortName(oldName)} was renamed to {Ref.GetShortName(newName)}.", [after[newName].Peeled], [newName]);
                }
            }
            if (remaining.Count > MaxRefsOfOneKind)
            {
                var noun = group.Key switch
                {
                    RefKind.Branch => "branches",
                    RefKind.RemoteBranch => "remote-tracking branches",
                    RefKind.Tag => "tags",
                    _ => "refs"
                };
                var isCreated = remaining.All(change => change.Old is null);
                var isDeleted = remaining.All(change => change.New is null);
                var verb = isCreated ? "created" : isDeleted ? "deleted" : "changed";
                Add(GetKind(group.Key, isCreated, isDeleted), $"{remaining.Count} {noun} were {verb}.", remaining.Select(change => change.New?.Peeled), remaining.Select(change => change.Name));
                continue;
            }
            foreach (var (name, old, current) in remaining) CompareRef(name, old, current);
        }

        // Symbolic refs like origin/HEAD follow another ref that is already reported. Stash entries are compared separately.
        static Dictionary<string, Ref> GetRefs(RepositoryState state) => state.Refs
            .Where(r => r.Target is not null && r.SymbolicTarget is null && r.Kind != RefKind.Stash).ToDictionary(r => r.Name);
    }

    private static EventKind GetKind(RefKind kind, bool isCreated, bool isDeleted) => kind switch
    {
        RefKind.Branch => isCreated ? EventKind.BranchCreated : isDeleted ? EventKind.BranchDeleted : EventKind.BranchMoved,
        RefKind.RemoteBranch => EventKind.RemoteUpdated,
        RefKind.Tag => EventKind.TagChanged,
        _ => EventKind.OtherRefChanged
    };

    private IEnumerable<(string OldName, string NewName)> FindRenamedBranches(Dictionary<string, Ref> before, Dictionary<string, Ref> after)
    {
        const string prefix = "Branch: renamed ";
        foreach (var r in after.Values.Where(r => r.Kind == RefKind.Branch && !before.ContainsKey(r.Name)))
        {
            // The message contains both full names, separated by " to ".
            if (_after.Log.LastOrDefault(entry => entry.RefName == r.Name) is not { } last || !last.Message.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var names = last.Message[prefix.Length..].Split(" to ");
            if (names is [var oldName, var newName] && newName == r.Name && before.TryGetValue(oldName, out var old) && !after.ContainsKey(oldName)
                && old.Target == r.Target) yield return (oldName, newName);
        }
    }

    private void CompareRef(string name, Ref? old, Ref? current)
    {
        var kind = (current ?? old)!.Kind;
        var subject = kind switch
        {
            RefKind.Branch => $"Branch {Ref.GetShortName(name)}",
            RefKind.RemoteBranch => Ref.GetShortName(name),
            RefKind.Tag => $"Tag {Ref.GetShortName(name)}",
            _ => $"Ref {name}"
        };
        var oldId = old is null ? null : old.Peeled ?? old.Target;
        var newId = current is null ? null : current.Peeled ?? current.Target;
        if (kind == RefKind.Branch && oldId is { } from && newId is { } to)
        {
            CompareTargets(subject, name, from, to);
            return;
        }

        var involved = TakeInvolved(oldId, newId);
        var note = kind == RefKind.RemoteBranch ? " (last known state of the remote)" : "";
        var text = (oldId, newId) switch
        {
            (_, null) => $"{subject} was deleted. It pointed to {oldId!.Value.ToShortString()}.",
            (null, _) => $"{subject} was created at {newId.Value.ToShortString()}{note}.",
            _ => $"{subject} now points to {newId.Value.ToShortString()}{note}."
        };
        Add(GetKind(kind, oldId is null, newId is null), involved.Introduction + text + involved.Consequence, [newId, .. involved.All, newId is null ? oldId : null], [name]);
    }

    /// <summary>Describes how a branch or a detached HEAD moved.</summary>
    private void CompareTargets(string subject, string refName, ObjectId oldId, ObjectId newId)
    {
        var (from, to) = (oldId.ToShortString(), newId.ToShortString());
        var entries = Reflog.FindEntries(_after, refName, oldId, newId);
        var operation = Reflog.FindOperation(_after, refName, oldId, newId);
        var cause = operation is null or "commit" ? "" : $" ({operation})";
        var isForward = GetAncestors(newId).Contains(oldId);
        var recreated = operation == "rebase" && !isForward ? CountRecreatedCommits(entries[^1], oldId, newId) : default;
        var isReplaced = !isForward && IsReplaced(oldId, newId, operation);
        var involved = TakeInvolved(oldId, newId);

        string text;
        EventKind kind;
        if (isReplaced)
        {
            kind = EventKind.CommitReplaced;
            var state = !_after.Commits.ContainsKey(oldId) ? "The old commit does not exist any more."
                : _after.UnreachableCommits.Contains(oldId) ? "The old commit still exists but is unreachable."
                : "The old commit is still reachable from another ref.";
            text = $"Commit {from} was replaced by {to}{(operation == "commit (amend)" ? " (amend)" : cause)}. {state}";
        }
        else if (recreated is { Count: > 0 })
        {
            kind = EventKind.Rebased;
            var verb = recreated.Count == 1 ? "was recreated with a new hash" : "were recreated with new hashes";
            text = $"{Count(recreated.Count, "commit")} {verb} on top of {recreated.Base.ToShortString()}. {subject} moved from {from} to {to} (rebase).{involved.Consequence}";
        }
        else if (isForward && involved.Added.Count == 0)
        {
            // A reset can lead forward as well, but that is not called a fast-forward.
            kind = operation is null or "merge" or "pull" or "rebase" ? EventKind.FastForward : EventKind.BranchMoved;
            text = (kind == EventKind.FastForward ? $"{subject} was fast-forwarded to {to}" : $"{subject} moved forward to {to}")
                + $"{cause}.{involved.Consequence}";
        }
        else if (GetAncestors(oldId).Contains(newId))
        {
            kind = EventKind.BranchMovedBack;
            text = $"{subject} moved back to {to}{cause}.{involved.Consequence}";
        }
        else
        {
            kind = !involved.Added.Contains(newId) ? EventKind.BranchMoved : _after.Commits[newId].Parents.Length > 1 ? EventKind.MergeCommit : EventKind.NewCommit;
            text = $"{involved.Introduction}{subject} moved from {from} to {to}{cause}.{involved.Consequence}";
        }
        Add(kind, text, [newId, .. involved.All, isReplaced ? oldId : null], [refName]);
    }

    /// <summary>The new commit takes the place of the old one, which is the only one that is left out.</summary>
    private bool IsReplaced(ObjectId oldId, ObjectId newId, string? operation) =>
        operation is null or "commit (amend)" && _added.Contains(newId)
        && _before.Commits.TryGetValue(oldId, out var old) && _after.Commits[newId].Parents.SequenceEqual(old.Parents);

    private (int Count, ObjectId Base) CountRecreatedCommits(LogEntry entry, ObjectId oldId, ObjectId newId)
    {
        // Format of the message: rebase (finish): refs/heads/feature onto id
        if (!ObjectId.TryParse(entry.Message.AsSpan(entry.Message.LastIndexOf(' ') + 1), out var onto) || !GetAncestors(newId).Contains(onto)) return default;
        var count = GetAncestors(newId).Count(id => !GetAncestors(onto).Contains(id) && !GetAncestors(oldId).Contains(id));
        return (count, onto);
    }

    private void CompareStashes()
    {
        var added = _after.Stashes.Except(_before.Stashes).ToList();
        var removed = _before.Stashes.Except(_after.Stashes).ToList();
        foreach (var id in added) TakeInvolved(null, id);
        foreach (var id in removed) TakeInvolved(id, null);
        if (added.Count > 0)
            Add(EventKind.StashAdded, added.Count == 1 ? $"Changes were stashed as stash@{{{_after.Stashes.IndexOf(added[0])}}}." : $"{added.Count} stash entries were added.", added.Select(id => (ObjectId?)id), []);
        if (removed.Count > 0)
            Add(EventKind.StashRemoved, removed.Count == 1 ? "A stash entry was removed." : $"{removed.Count} stash entries were removed.", removed.Select(id => (ObjectId?)id), []);
    }

    private void CompareHead()
    {
        var (before, after) = (_before.Head, _after.Head);
        if (after.Branch is not null ? after.Branch == before.Branch : before == after) return;
        // The movement of a detached HEAD is described like that of a branch if it led to new commits.
        if (before is { IsDetached: true, Target: { } oldId } && after is { IsDetached: true, Target: { } newId } && _added.Overlaps(GetAncestors(newId)))
        {
            CompareTargets("HEAD (detached)", "HEAD", oldId, newId);
            return;
        }
        // Only a detached HEAD can be the last one that led to a commit.
        var involved = TakeInvolved(before.IsDetached ? before.Target : null, after.Target);
        Add(after.IsDetached ? EventKind.HeadDetached : EventKind.HeadSwitched, $"{involved.Introduction}HEAD now points {Describe(after)}.{(after.Target is null ? " This branch has no commits yet." : "")}{involved.Consequence}",
            [after.Target, .. involved.All], after.Branch is { } branch ? ["HEAD", branch] : ["HEAD"]);
    }

    private static string Describe(Head head) => head switch
    {
        { Branch: { } branch } => $"to branch {Ref.GetShortName(branch)}",
        { Target: { } target } => $"directly to commit {target.ToShortString()} (detached)",
        _ => "to nothing that could be read"
    };

    private void CompareWorktrees()
    {
        var before = _before.OtherWorktrees.DistinctBy(other => other.Worktree).ToDictionary(other => other.Worktree, other => other.Head);
        var after = _after.OtherWorktrees.DistinctBy(other => other.Worktree).ToDictionary(other => other.Worktree, other => other.Head);
        foreach (var (name, head) in after)
        {
            var old = before.GetValueOrDefault(name);
            // If the branch stays the same, its movement was already described.
            if (old is not null && (head.Branch is not null ? head.Branch == old.Branch : head == old)) continue;
            var involved = TakeInvolved(old is { IsDetached: true } ? old.Target : null, head.Target);
            Add(EventKind.WorktreeChanged, involved.Introduction + (old is null ? $"Worktree {name} was added. Its own HEAD points {Describe(head)}." : $"HEAD of worktree {name} now points {Describe(head)}.")
                + involved.Consequence, [head.Target, .. involved.All], []);
        }
        foreach (var (name, head) in before.Where(pair => !after.ContainsKey(pair.Key)))
        {
            var involved = TakeInvolved(head.Target, null);
            Add(EventKind.WorktreeChanged, $"Worktree {name} was removed.{involved.Consequence}", [.. involved.All], []);
        }
    }

    private void CompareUpstreams()
    {
        var existing = _before.Refs.Select(r => r.Name).Intersect(_after.Refs.Select(r => r.Name)).ToHashSet();
        foreach (var name in _before.Upstreams.Keys.Union(_after.Upstreams.Keys).Where(existing.Contains).Order(StringComparer.Ordinal))
        {
            var upstream = _after.Upstreams.GetValueOrDefault(name);
            if (upstream == _before.Upstreams.GetValueOrDefault(name)) continue;
            Add(EventKind.UpstreamChanged, upstream is null ? $"Branch {Ref.GetShortName(name)} has no upstream any more." : $"{Ref.GetShortName(upstream)} is now the upstream of branch {Ref.GetShortName(name)}.",
                [], upstream is null ? [name] : [name, upstream]);
        }
    }

    private void CompareOperations()
    {
        foreach (var (operation, name) in OperationNames)
        {
            var isActive = _after.Operations.HasFlag(operation);
            if (isActive != _before.Operations.HasFlag(operation)) Add(isActive ? EventKind.OperationStarted : EventKind.OperationEnded, isActive ? $"A {name} is in progress." : $"The {name} is no longer in progress.", [], []);
        }
    }

    /// <summary>Commits that do not belong to any described change.</summary>
    private void AddRemainingCommits()
    {
        var unreachable = _added.Where(_after.UnreachableCommits.Contains).ToList();
        var reachable = _added.Except(unreachable).ToList();
        AddEvent(EventKind.NewCommit, reachable, count => count == 1 ? "1 new commit appeared." : $"{count} new commits appeared.");
        AddEvent(EventKind.ReachabilityChanged, unreachable, count => count == 1 ? "1 new commit appeared that no ref leads to." : $"{count} new commits appeared that no ref leads to.");
        AddEvent(EventKind.ReachabilityChanged, _lost, count => $"{Count(count, "commit")} became unreachable.");
        AddEvent(EventKind.ReachabilityChanged, _found, count => count == 1 ? "1 commit is reachable again." : $"{count} commits are reachable again.");

        void AddEvent(EventKind kind, IReadOnlyCollection<ObjectId> commits, Func<int, string> getText)
        {
            if (commits.Count > 0) Add(kind, getText(commits.Count), commits.Select(id => (ObjectId?)id), []);
        }
    }

    private void CompareObjects()
    {
        var missing = FindDamage(_after).Except(FindDamage(_before)).Count();
        if (missing > 0)
            Add(EventKind.Damaged, $"{Count(missing, "commit")} cannot be found although other commits or refs need {(missing == 1 ? "it" : "them")}. The repository is incomplete.", [], []);
        // New objects would hide how many were removed, so the number is only known without them.
        var removed = _before.ObjectCount - _after.ObjectCount;
        if (removed > 0 && missing == 0 && _after.Commits.Keys.All(_before.Commits.ContainsKey))
            Add(EventKind.ObjectsRemoved, $"{Count(removed, "unreachable object")} {(removed == 1 ? "was" : "were")} removed from the repository.", [], []);

        // Git removes unreachable commits one after the other, so their parents can be missing without any damage.
        static IEnumerable<ObjectId> FindDamage(RepositoryState state) =>
            state.MissingCommits.Except(state.UnreachableCommits.SelectMany(id => state.Commits[id].Parents));
    }
}
