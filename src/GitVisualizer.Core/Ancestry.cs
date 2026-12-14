using System.Collections.Immutable;

namespace GitVisualizer.Core;

/// <param name="Upstream">Full name of the ref.</param>
/// <param name="Exists">False if the upstream was deleted or never fetched. The numbers have no meaning then.</param>
/// <param name="Ahead">Number of commits that only the branch contains.</param>
/// <param name="Behind">Number of commits that only the upstream contains.</param>
public sealed record Tracking(string Upstream, bool Exists, int Ahead, int Behind);

/// <summary>Questions about which commits can be reached from others.</summary>
public static class Ancestry
{
    /// <summary>The result contains the starting points and can contain ids of missing commits.</summary>
    public static HashSet<ObjectId> Find(
        IEnumerable<ObjectId> starts, IReadOnlyDictionary<ObjectId, Commit> commits, ImmutableHashSet<ObjectId> shallow)
    {
        var result = new HashSet<ObjectId>();
        var pending = new Stack<ObjectId>(starts);
        while (pending.TryPop(out var id))
        {
            if (!result.Add(id) || shallow.Contains(id) || !commits.TryGetValue(id, out var commit)) continue;
            foreach (var parent in commit.Parents) pending.Push(parent);
        }
        return result;
    }

    public static HashSet<ObjectId> Find(RepositoryState state, ObjectId start) => Find([start], state.Commits, state.ShallowCommits);

    /// <summary>Compares every branch with its upstream.</summary>
    public static ImmutableDictionary<string, Tracking> GetTracking(RepositoryState state)
    {
        var targets = state.Refs.Where(r => r.Peeled is not null).ToDictionary(r => r.Name, r => r.Peeled!.Value);
        var ancestors = new Dictionary<ObjectId, HashSet<ObjectId>>();
        return state.Upstreams.Where(pair => targets.ContainsKey(pair.Key)).ToImmutableDictionary(pair => pair.Key, pair =>
        {
            if (!targets.TryGetValue(pair.Value, out var upstream)) return new Tracking(pair.Value, false, 0, 0);
            var branch = targets[pair.Key];
            return branch == upstream
                ? new Tracking(pair.Value, true, 0, 0)
                : new Tracking(pair.Value, true, CountOnlyIn(branch, upstream), CountOnlyIn(upstream, branch));
        });

        int CountOnlyIn(ObjectId first, ObjectId second) =>
            GetAncestors(first).Count(id => !GetAncestors(second).Contains(id) && state.Commits.ContainsKey(id));

        HashSet<ObjectId> GetAncestors(ObjectId id) =>
            ancestors.TryGetValue(id, out var result) ? result : ancestors[id] = Find(state, id);
    }
}
