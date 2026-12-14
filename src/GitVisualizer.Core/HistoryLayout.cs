using System.Collections.Immutable;

namespace GitVisualizer.Core;

public enum CommitNodeKind { Commit, Stash, Section }

/// <param name="Commit">For a section its oldest commit, which stays the same if the section grows.</param>
/// <param name="Parents">Parents to display. The additional parents of stash entries only have a technical purpose and are omitted.</param>
/// <param name="Row">Position along the history, 0 is the newest commit. Every commit has its own row.</param>
/// <param name="Lane">Position across the history, 0 is on the left or at the top.</param>
/// <param name="Section">Commits that are represented by this single node, the newest first. Empty for all other kinds.</param>
public sealed record CommitNode(
    Commit Commit,
    ImmutableArray<ObjectId> Parents,
    int Row,
    int Lane,
    bool IsUnreachable,
    CommitNodeKind Kind,
    ImmutableArray<Commit> Section);

/// <param name="ParentIndex">Position in the list of parents, 0 is the first parent.</param>
/// <param name="Parent">Null if the parent is not displayed because it is missing, cut off or beyond the limit.</param>
/// <param name="Lane">Lane in which the edge runs between the rows of child and parent.</param>
public sealed record CommitEdge(CommitNode Child, ObjectId ParentId, int ParentIndex, CommitNode? Parent, int Lane);

public sealed record HistoryOptions
{
    public bool ShowUnreachable { get; init; } = true;

    /// <summary>Replaces long linear sections without refs by a single node.</summary>
    public bool CollapseSections { get; init; }

    /// <summary>Sections that contain one of these commits are not collapsed.</summary>
    public ImmutableHashSet<ObjectId> ExpandedCommits { get; init; } = [];

    public int Limit { get; init; } = HistoryLayout.DefaultLimit;
}

/// <summary>
/// Arrangement of the commits. It only depends on the state and the previous arrangement.
/// Commits that were already displayed always keep their lane.
/// </summary>
public sealed class HistoryLayout
{
    public const int DefaultLimit = 2000;
    public const int MinSectionLength = 5;

    // Includes commits that are hidden at the moment, so they return to the same place.
    private readonly ImmutableDictionary<ObjectId, int> _knownLanes;

    private HistoryLayout(
        ImmutableArray<CommitNode> nodes, ImmutableArray<CommitEdge> edges, int hiddenCount, ImmutableDictionary<ObjectId, int> earlierLanes)
    {
        Nodes = nodes;
        Edges = edges;
        HiddenCount = hiddenCount;
        ById = nodes
            .SelectMany(node => node.Kind == CommitNodeKind.Section ? node.Section.Select(commit => (commit.Id, Node: node)) : [(node.Commit.Id, node)])
            .ToImmutableDictionary(pair => pair.Id, pair => pair.Node);
        _knownLanes = earlierLanes.SetItems(ById.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Lane)));
        LaneCount = Math.Max(nodes.Select(node => node.Lane).DefaultIfEmpty(-1).Max(), edges.Select(edge => edge.Lane).DefaultIfEmpty(-1).Max()) + 1;
    }

    /// <summary>All displayed commits in the order of their rows.</summary>
    public ImmutableArray<CommitNode> Nodes { get; }

    public ImmutableArray<CommitEdge> Edges { get; }

    /// <summary>The node of every displayed commit. All commits of a section lead to the same node.</summary>
    public ImmutableDictionary<ObjectId, CommitNode> ById { get; }

    public int LaneCount { get; }

    /// <summary>Number of older commits that are not displayed because of the limit.</summary>
    public int HiddenCount { get; }

    public static HistoryLayout Create(RepositoryState state, HistoryLayout? previous = null, HistoryOptions? options = null)
    {
        options ??= new HistoryOptions();
        var order = SortTopologically(SelectItems(state, options));
        var displayed = order.Take(options.Limit).ToList();
        var hiddenCount = order.Count - displayed.Count;
        if (options.CollapseSections) displayed = CollapseSections(state, displayed, options.ExpandedCommits);

        var rows = new Dictionary<ObjectId, int>();
        for (var row = 0; row < displayed.Count; row++)
        {
            rows[displayed[row].Commit.Id] = row;
            foreach (var commit in displayed[row].Section) rows[commit.Id] = row;
        }

        var earlierLanes = previous is null
            ? ImmutableDictionary<ObjectId, int>.Empty
            : previous._knownLanes.RemoveRange(previous._knownLanes.Keys.Where(id => !state.Commits.ContainsKey(id)));
        var lanes = new LaneAssignment(displayed, rows, earlierLanes).Assign(FindChains(state, displayed, rows));
        var nodes = displayed
            .Select((item, row) => new CommitNode(item.Commit, item.Parents, row, lanes[row],
                state.UnreachableCommits.Contains(item.Commit.Id), item.Kind, item.Section))
            .ToImmutableArray();
        return new HistoryLayout(nodes, EdgeRouter.Route(nodes, rows), hiddenCount, earlierLanes);
    }

    /// <summary>A node before its position is known.</summary>
    private sealed record Item(Commit Commit, ImmutableArray<ObjectId> Parents, CommitNodeKind Kind, ImmutableArray<Commit> Section);

    private static Dictionary<ObjectId, Item> SelectItems(RepositoryState state, HistoryOptions options)
    {
        var stashes = state.Stashes.Where(state.Commits.ContainsKey).ToHashSet();
        var helpers = FindStashHelpers(state, stashes);
        var result = new Dictionary<ObjectId, Item>();
        foreach (var (id, commit) in state.Commits)
        {
            if (helpers.Contains(id) || !options.ShowUnreachable && state.UnreachableCommits.Contains(id)) continue;
            result.Add(id, stashes.Contains(id)
                ? new Item(commit, [.. commit.Parents.Take(1)], CommitNodeKind.Stash, [])
                : new Item(commit, commit.Parents, CommitNodeKind.Commit, []));
        }
        return result;
    }

    /// <summary>Git stores index and untracked files of a stash entry in additional commits that nothing else refers to.</summary>
    private static HashSet<ObjectId> FindStashHelpers(RepositoryState state, HashSet<ObjectId> stashes)
    {
        var helpers = stashes.SelectMany(id => state.Commits[id].Parents.Skip(1)).ToHashSet();
        if (helpers.Count == 0) return helpers;
        helpers.ExceptWith(FindReferencedCommits(state));
        helpers.ExceptWith(state.Commits.Values
            .Where(commit => !stashes.Contains(commit.Id) && !helpers.Contains(commit.Id)).SelectMany(commit => commit.Parents).ToList());
        return helpers;
    }

    private static IEnumerable<ObjectId> FindReferencedCommits(RepositoryState state) =>
        state.Refs.Select(r => r.Peeled).Append(state.Head.Target).Concat(state.OtherWorktrees.Select(other => other.Head.Target)).OfType<ObjectId>();

    /// <summary>Children come before their parents. Only if this allows a choice, the newer commit comes first.</summary>
    private static List<Item> SortTopologically(Dictionary<ObjectId, Item> items)
    {
        var openChildren = CountChildren(items.Values);
        var ready = new PriorityQueue<Item, (long, ObjectId)>();
        foreach (var item in items.Values.Where(item => !openChildren.ContainsKey(item.Commit.Id))) Enqueue(item);

        var result = new List<Item>(items.Count);
        while (ready.TryDequeue(out var item, out _))
        {
            result.Add(item);
            foreach (var parent in item.Parents.Distinct())
                if (--openChildren[parent] == 0 && items.TryGetValue(parent, out var next)) Enqueue(next);
        }
        return result;

        void Enqueue(Item item) => ready.Enqueue(item, (-item.Commit.Committer.When.ToUnixTimeSeconds(), item.Commit.Id));
    }

    private static Dictionary<ObjectId, int> CountChildren(IEnumerable<Item> items)
    {
        var result = new Dictionary<ObjectId, int>();
        foreach (var parent in items.SelectMany(item => item.Parents.Distinct())) result[parent] = result.GetValueOrDefault(parent) + 1;
        return result;
    }

    /// <summary>
    /// Replaces sequences of commits with exactly one child and one parent. A section takes the place of its newest commit.
    /// </summary>
    private static List<Item> CollapseSections(RepositoryState state, List<Item> items, ImmutableHashSet<ObjectId> expanded)
    {
        var children = CountChildren(items);
        var referenced = FindReferencedCommits(state).ToHashSet();
        var displayed = items.Select(item => item.Commit.Id).ToHashSet();
        var inner = items.Where(item => item.Kind == CommitNodeKind.Commit
                && item.Parents.Length == 1 && displayed.Contains(item.Parents[0])
                && children.GetValueOrDefault(item.Commit.Id) == 1 && !referenced.Contains(item.Commit.Id))
            .ToDictionary(item => item.Commit.Id);

        var result = new List<Item>();
        var collapsed = new HashSet<ObjectId>();
        foreach (var item in items)
        {
            if (collapsed.Contains(item.Commit.Id)) continue;
            var section = new List<Item>();
            var isUnreachable = state.UnreachableCommits.Contains(item.Commit.Id);
            for (var id = item.Commit.Id;
                 inner.TryGetValue(id, out var next) && state.UnreachableCommits.Contains(id) == isUnreachable;
                 id = next.Parents[0])
            {
                section.Add(next);
                inner.Remove(id); // Shorter parts of the same section are not considered again.
            }
            if (section.Count < MinSectionLength || section.Any(member => expanded.Contains(member.Commit.Id)))
            {
                result.Add(item);
                continue;
            }
            collapsed.UnionWith(section.Select(member => member.Commit.Id));
            result.Add(new Item(section[^1].Commit, section[^1].Parents, CommitNodeKind.Section, [.. section.Select(member => member.Commit)]));
        }
        return result;
    }

    /// <summary>
    /// Divides the commits into chains of first parents. A chain is drawn as a straight line if possible.
    /// Chains of important refs come first, unreachable commits last.
    /// </summary>
    private static List<List<int>> FindChains(RepositoryState state, List<Item> items, Dictionary<ObjectId, int> rows)
    {
        var assigned = new bool[items.Count];
        var starts = state.Refs.Where(r => r.Peeled is not null)
            .OrderBy(r => GetPriority(r.Name)).ThenBy(r => r.Name, StringComparer.Ordinal).Select(r => r.Peeled)
            .Append(state.Head.Target)
            .OfType<ObjectId>().Where(rows.ContainsKey).Select(id => rows[id])
            .Concat(Enumerable.Range(0, items.Count)
                .OrderBy(row => state.UnreachableCommits.Contains(items[row].Commit.Id) ? 2 : items[row].Kind == CommitNodeKind.Stash ? 1 : 0));

        var chains = new List<List<int>>();
        foreach (var start in starts)
        {
            var chain = new List<int>();
            for (var row = start; !assigned[row];)
            {
                assigned[row] = true;
                chain.Add(row);
                if (items[row].Parents.IsEmpty || !rows.TryGetValue(items[row].Parents[0], out row)) break;
            }
            if (chain.Count > 0) chains.Add(chain);
        }
        return chains;
    }

    private static int GetPriority(string refName) => refName switch
    {
        "refs/heads/main" => 0,
        "refs/heads/master" => 1,
        _ when refName.StartsWith("refs/heads/", StringComparison.Ordinal) => 2,
        _ when refName.StartsWith("refs/remotes/", StringComparison.Ordinal) => 3,
        _ when refName.StartsWith("refs/tags/", StringComparison.Ordinal) => 4,
        _ => 5
    };

    /// <summary>Rows of every lane that are used by commits or by the line to the first parent.</summary>
    private sealed class LaneAssignment
    {
        private readonly List<Item> _items;
        private readonly Dictionary<ObjectId, int> _rows;
        private readonly int?[] _lanes;
        private readonly int[] _firstMergeRow;
        private readonly List<List<(int Top, int Bottom)>> _used = [];

        public LaneAssignment(List<Item> items, Dictionary<ObjectId, int> rows, ImmutableDictionary<ObjectId, int> earlierLanes)
        {
            _items = items;
            _rows = rows;
            _lanes = items.Select(item => earlierLanes.TryGetValue(item.Commit.Id, out var lane) ? lane : (int?)null).ToArray();
            _firstMergeRow = Enumerable.Range(0, items.Count).ToArray();
            for (var row = items.Count - 1; row >= 0; row--)
                foreach (var parent in items[row].Parents.Skip(1))
                    if (rows.TryGetValue(parent, out var parentRow)) _firstMergeRow[parentRow] = row;
            for (var row = 0; row < items.Count; row++)
                if (_lanes[row] is { } lane) Reserve(lane, row, GetBottom(row));
        }

        public int[] Assign(List<List<int>> chains)
        {
            foreach (var chain in chains) AssignChain(chain);
            return _lanes.Select(lane => lane!.Value).ToArray();
        }

        private void AssignChain(List<int> chain)
        {
            // Parents come first because their children continue the same lane.
            for (var end = chain.Count - 1; end >= 0; end--)
            {
                if (_lanes[chain[end]] is not null) continue;
                var start = end;
                while (start > 0 && _lanes[chain[start - 1]] is null) start--;

                var top = chain[start];
                var bottom = GetBottom(chain[end]);
                var lane = FindLane(top, bottom, GetParentLane(chain[end]), start == 0 ? _firstMergeRow[top] : top);
                for (var i = start; i <= end; i++) _lanes[chain[i]] = lane;
                Reserve(lane, top, bottom);
                end = start;
            }
        }

        private int? GetParentLane(int row) =>
            _items[row].Parents.IsEmpty || !_rows.TryGetValue(_items[row].Parents[0], out var parent) ? null : _lanes[parent];

        /// <summary>The line to the first parent ends directly above its row.</summary>
        private int GetBottom(int row) =>
            _items[row].Parents.IsEmpty || !_rows.TryGetValue(_items[row].Parents[0], out var parent) ? row : parent - 1;

        private int FindLane(int top, int bottom, int? parentLane, int mergeRow)
        {
            if (parentLane is { } preferred && IsFree(preferred, top, bottom)) return preferred;
            // The line from a merge commit down to this chain should be straight as well.
            for (var lane = 0; ; lane++)
                if (IsFree(lane, Math.Min(top, mergeRow + 1), bottom)) return lane;
        }

        private bool IsFree(int lane, int top, int bottom) =>
            lane >= _used.Count || _used[lane].All(range => range.Bottom < top || range.Top > bottom);

        private void Reserve(int lane, int top, int bottom)
        {
            while (_used.Count <= lane) _used.Add([]);
            _used[lane].Add((top, bottom));
        }
    }

    /// <summary>Selects lanes for edges so that they neither cross commits nor overlap unrelated edges.</summary>
    private sealed class EdgeRouter
    {
        private readonly ImmutableArray<CommitNode> _nodes;
        private readonly List<List<int>> _commitRows = [];
        private readonly List<List<(int Child, int Parent)>> _edges = [];

        private EdgeRouter(ImmutableArray<CommitNode> nodes)
        {
            _nodes = nodes;
            foreach (var node in nodes) GetOrAdd(_commitRows, node.Lane).Add(node.Row);
        }

        public static ImmutableArray<CommitEdge> Route(ImmutableArray<CommitNode> nodes, Dictionary<ObjectId, int> rows)
        {
            var router = new EdgeRouter(nodes);
            return nodes
                .SelectMany(node => node.Parents.Select((parent, index) => (Node: node, Parent: parent, Index: index)))
                .OrderBy(edge => Math.Min(edge.Index, 1)).ThenBy(edge => edge.Node.Row).ThenBy(edge => edge.Index)
                .Select(edge => rows.TryGetValue(edge.Parent, out var row)
                    ? new CommitEdge(edge.Node, edge.Parent, edge.Index, nodes[row], router.FindLane(edge.Node, nodes[row], edge.Index == 0))
                    : new CommitEdge(edge.Node, edge.Parent, edge.Index, null, edge.Node.Lane))
                .ToImmutableArray();
        }

        private int FindLane(CommitNode child, CommitNode parent, bool isFirstParent)
        {
            if (parent.Row == child.Row + 1) return child.Lane;
            var lane = FindFreeLane(child, parent, isFirstParent);
            GetOrAdd(_edges, lane).Add((child.Row, parent.Row));
            return lane;
        }

        private int FindFreeLane(CommitNode child, CommitNode parent, bool isFirstParent)
        {
            var (first, second) = isFirstParent ? (child.Lane, parent.Lane) : (parent.Lane, child.Lane);
            if (IsFree(first, child.Row, parent.Row)) return first;
            if (IsFree(second, child.Row, parent.Row)) return second;
            for (var distance = 1; ; distance++)
            {
                if (IsFree(first + distance, child.Row, parent.Row)) return first + distance;
                if (first >= distance && IsFree(first - distance, child.Row, parent.Row)) return first - distance;
            }
        }

        private bool IsFree(int lane, int childRow, int parentRow)
        {
            if (lane < _commitRows.Count)
            {
                var next = _commitRows[lane].BinarySearch(childRow + 1);
                if (next < 0) next = ~next;
                if (next < _commitRows[lane].Count && _commitRows[lane][next] < parentRow) return false;
            }
            // Edges with a common end may share a line.
            return lane >= _edges.Count || _edges[lane].All(edge =>
                edge.Child == childRow || edge.Parent == parentRow || edge.Parent <= childRow || edge.Child >= parentRow);
        }

        private static List<T> GetOrAdd<T>(List<List<T>> lists, int index)
        {
            while (lists.Count <= index) lists.Add([]);
            return lists[index];
        }
    }
}
