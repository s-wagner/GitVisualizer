namespace GitVisualizer.Core;

/// <summary>What the reflog knows about an unreachable commit.</summary>
/// <param name="IsKept">An entry of the reflog leads to the commit, so Git does not remove it yet.</param>
/// <param name="Cause">The entry that made the commit unreachable, null if the reflog does not contain it.</param>
public sealed record LostCommit(bool IsKept, LogEntry? Cause)
{
    public static LostCommit Find(RepositoryState state, ObjectId id)
    {
        // The commit itself and all commits from which it can be reached.
        var children = state.Commits.Values.SelectMany(commit => commit.Parents.Select(parent => (parent, commit.Id))).ToLookup(pair => pair.parent, pair => pair.Id);
        var descendants = new HashSet<ObjectId>();
        var pending = new Stack<ObjectId>([id]);
        while (pending.TryPop(out var next))
        {
            if (!descendants.Add(next)) continue;
            foreach (var child in children[next]) pending.Push(child);
        }

        // Stash entries are removed from their log, so it never contains the reason.
        var entries = state.Log.Where(entry => entry.RefName != "refs/stash").ToList();
        var cause = entries
            .Select((entry, index) => (Entry: entry, Index: index))
            .Where(item => Contains(item.Entry.Old) && !Contains(item.Entry.New))
            // HEAD often moves together with its branch. The branch is more important because it kept the commit reachable.
            .OrderBy(item => item.Entry.When).ThenBy(item => item.Entry.RefName.EndsWith("HEAD", StringComparison.Ordinal) ? 0 : 1).ThenBy(item => item.Index)
            .LastOrDefault().Entry;
        return new LostCommit(entries.Any(entry => Contains(entry.Old) || Contains(entry.New)), cause);

        bool Contains(ObjectId? other) => other is { } value && descendants.Contains(value);
    }
}

/// <summary>Interprets the messages of the reflog.</summary>
public static class Reflog
{
    // Any text can be recorded with a ref, so only known operations are regarded as a cause.
    private static readonly string[] Operations =
        ["am", "branch", "checkout", "cherry-pick", "clone", "fetch", "merge", "pull", "push", "rebase", "reset", "revert", "switch"];

    /// <summary>Operation that caused the entry, e.g. "reset" or "commit (amend)". Null if it is unknown.</summary>
    public static string? GetOperation(string message)
    {
        var end = message.IndexOf(':');
        var text = end < 0 ? message : message[..end];
        var first = text.Split(' ', 2)[0];
        // "pull --rebase" ends with the same entry as a rebase.
        if (first == "pull" && message.Contains("(finish)", StringComparison.Ordinal)) return "rebase";
        return first switch
        {
            "commit" => text switch
            {
                "commit" or "commit (initial)" => "commit",
                "commit (amend)" => "commit (amend)",
                "commit (merge)" => "merge",
                "commit (cherry-pick)" => "cherry-pick",
                _ => null
            },
            _ => Operations.Contains(first) ? first : null
        };
    }

    /// <summary>Finds the operation that moved a ref. Null if several different ones were involved.</summary>
    public static string? FindOperation(RepositoryState state, string refName, ObjectId? oldId, ObjectId newId) =>
        FindEntries(state, refName, oldId, newId).Select(entry => GetOperation(entry.Message)).Distinct().ToList() is [var operation] ? operation : null;

    /// <summary>The entries that lead from the old to the new commit without a gap. Empty if there are none.</summary>
    public static List<LogEntry> FindEntries(RepositoryState state, string refName, ObjectId? oldId, ObjectId newId)
    {
        var entries = state.Log.Where(entry => entry.RefName == refName).ToList();
        var result = new List<LogEntry>();
        ObjectId? expected = newId;
        for (var i = entries.FindLastIndex(entry => entry.New == newId); i >= 0; i--)
        {
            if (entries[i].New != expected) return [];
            result.Insert(0, entries[i]);
            expected = entries[i].Old;
            if (expected == oldId) return result;
        }
        return [];
    }
}
