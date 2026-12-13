using System.Collections.Immutable;

namespace GitVisualizer.Core;

/// <param name="Row">Vertical position, 0 is the newest commit. Every commit has its own row.</param>
/// <param name="Lane">Horizontal position, 0 is on the left.</param>
public sealed record CommitNode(Commit Commit, int Row, int Lane, bool IsUnreachable);

/// <param name="ParentIndex">Position in the list of parents, 0 is the first parent.</param>
/// <param name="Parent">Null if the parent is not displayed because it is missing, cut off or beyond the limit.</param>
/// <param name="Lane">Lane in which the edge runs between the rows of child and parent.</param>
public sealed record CommitEdge(CommitNode Child, ObjectId ParentId, int ParentIndex, CommitNode? Parent, int Lane);

/// <summary>
/// Arrangement of the commits. It only depends on the state and the previous arrangement.
/// Commits that were already displayed always keep their lane.
/// </summary>
public sealed class HistoryLayout
{
    public const int DefaultLimit = 2000;

    private HistoryLayout(ImmutableArray<CommitNode> nodes, ImmutableArray<CommitEdge> edges, int hiddenCount)
    {
        Nodes = nodes;
        Edges = edges;
        HiddenCount = hiddenCount;
        ById = nodes.ToImmutableDictionary(node => node.Commit.Id);
        LaneCount = Math.Max(nodes.Select(node => node.Lane).DefaultIfEmpty(-1).Max(), edges.Select(edge => edge.Lane).DefaultIfEmpty(-1).Max()) + 1;
    }

    /// <summary>All displayed commits in the order of their rows.</summary>
    public ImmutableArray<CommitNode> Nodes { get; }

    public ImmutableArray<CommitEdge> Edges { get; }
    public ImmutableDictionary<ObjectId, CommitNode> ById { get; }
    public int LaneCount { get; }

    /// <summary>Number of older commits that are not displayed because of the limit.</summary>
    public int HiddenCount { get; }

    public static HistoryLayout Create(RepositoryState state, HistoryLayout? previous = null, int limit = DefaultLimit)
    {
        var order = SortTopologically(state);
        var displayed = order.Take(limit).ToList();
        var rows = new Dictionary<ObjectId, int>();
        foreach (var commit in displayed) rows.Add(commit.Id, rows.Count);

        var lanes = new LaneAssignment(displayed, rows, previous).Assign(FindChains(state, displayed, rows));
        var nodes = displayed
            .Select((commit, row) => new CommitNode(commit, row, lanes[row], state.UnreachableCommits.Contains(commit.Id)))
            .ToImmutableArray();
        return new HistoryLayout(nodes, EdgeRouter.Route(nodes, rows), order.Count - displayed.Count);
    }

    /// <summary>Children come before their parents. Only if this allows a choice, the newer commit comes first.</summary>
    private static List<Commit> SortTopologically(RepositoryState state)
    {
        var openChildren = new Dictionary<ObjectId, int>();
        foreach (var parent in state.Commits.Values.SelectMany(commit => commit.Parents.Distinct()))
            openChildren[parent] = openChildren.GetValueOrDefault(parent) + 1;

        var ready = new PriorityQueue<Commit, (long, ObjectId)>();
        foreach (var commit in state.Commits.Values.Where(commit => !openChildren.ContainsKey(commit.Id))) Enqueue(commit);

        var result = new List<Commit>(state.Commits.Count);
        while (ready.TryDequeue(out var commit, out _))
        {
            result.Add(commit);
            foreach (var parent in commit.Parents.Distinct())
                if (--openChildren[parent] == 0 && state.Commits.TryGetValue(parent, out var next)) Enqueue(next);
        }
        return result;

        void Enqueue(Commit commit) => ready.Enqueue(commit, (-commit.Committer.When.ToUnixTimeSeconds(), commit.Id));
    }

    /// <summary>
    /// Divides the commits into chains of first parents. A chain is drawn as a straight line if possible.
    /// Chains of important refs come first, unreachable commits last.
    /// </summary>
    private static List<List<int>> FindChains(RepositoryState state, List<Commit> commits, Dictionary<ObjectId, int> rows)
    {
        var assigned = new bool[commits.Count];
        var starts = state.Refs.Where(r => r.Peeled is not null)
            .OrderBy(r => GetPriority(r.Name)).ThenBy(r => r.Name, StringComparer.Ordinal).Select(r => r.Peeled)
            .Append(state.Head.Target)
            .OfType<ObjectId>().Where(rows.ContainsKey).Select(id => rows[id])
            .Concat(Enumerable.Range(0, commits.Count).OrderBy(row => state.UnreachableCommits.Contains(commits[row].Id)));

        var chains = new List<List<int>>();
        foreach (var start in starts)
        {
            var chain = new List<int>();
            for (var row = start; !assigned[row];)
            {
                assigned[row] = true;
                chain.Add(row);
                if (commits[row].Parents.IsEmpty || !rows.TryGetValue(commits[row].Parents[0], out row)) break;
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
        private readonly List<Commit> _commits;
        private readonly Dictionary<ObjectId, int> _rows;
        private readonly int?[] _lanes;
        private readonly int[] _firstMergeRow;
        private readonly List<List<(int Top, int Bottom)>> _used = [];

        public LaneAssignment(List<Commit> commits, Dictionary<ObjectId, int> rows, HistoryLayout? previous)
        {
            _commits = commits;
            _rows = rows;
            _lanes = commits.Select(commit => previous?.ById.GetValueOrDefault(commit.Id)?.Lane).ToArray();
            _firstMergeRow = Enumerable.Range(0, commits.Count).ToArray();
            for (var row = commits.Count - 1; row >= 0; row--)
                foreach (var parent in commits[row].Parents.Skip(1))
                    if (rows.TryGetValue(parent, out var parentRow)) _firstMergeRow[parentRow] = row;
            for (var row = 0; row < commits.Count; row++)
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
            _commits[row].Parents.IsEmpty || !_rows.TryGetValue(_commits[row].Parents[0], out var parent) ? null : _lanes[parent];

        /// <summary>The line to the first parent ends directly above its row.</summary>
        private int GetBottom(int row) =>
            _commits[row].Parents.IsEmpty || !_rows.TryGetValue(_commits[row].Parents[0], out var parent) ? row : parent - 1;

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
                .SelectMany(node => node.Commit.Parents.Select((parent, index) => (Node: node, Parent: parent, Index: index)))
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
