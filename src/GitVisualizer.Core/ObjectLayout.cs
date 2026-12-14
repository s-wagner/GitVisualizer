using System.Collections.Immutable;

namespace GitVisualizer.Core;

/// <summary>A summary represents several entries of the index.</summary>
public enum ObjectNodeKind { Index, Tree, Blob, Tag, Submodule, Summary }

/// <summary>Tells which of two compared commits uses an object.</summary>
public enum ObjectUse { Unknown, Both, OnlyNewer, OnlyOlder }

/// <param name="Id">Null for the index and for summaries, which are not objects.</param>
/// <param name="Column">Horizontal position beside the commits.</param>
/// <param name="Y">Vertical position in rows.</param>
/// <param name="CanToggle">The entries can be displayed or hidden.</param>
/// <param name="Text">Only for summaries.</param>
public sealed record ObjectNode(
    ObjectNodeKind Kind, ObjectId? Id, int Column, double Y, bool IsExpanded, bool IsDangling, bool CanToggle, ObjectUse Use, string? Text);

/// <param name="Commit">Commit that refers to its root tree, null for entries of trees and the index.</param>
/// <param name="Y">
/// Vertical position of the name. Every edge has its own position, so names never overlap
/// even if several edges lead to the same object.
/// </param>
public sealed record ObjectEdge(CommitNode? Commit, ObjectNode? Source, ObjectNode Target, string Name, double Y);

/// <summary>An annotated tag refers to a commit, so this edge leads back to the history.</summary>
public sealed record TagEdge(ObjectNode Tag, CommitNode Commit);

/// <summary>The part of the index that is displayed. Staged changes are more important than unchanged files.</summary>
/// <param name="Entries">Name at the edge and the entry itself.</param>
/// <param name="Summaries">Descriptions of the entries that are not displayed.</param>
public sealed record IndexSummary(ImmutableArray<(string Name, IndexEntry Entry)> Entries, ImmutableArray<string> Summaries, bool IsExpanded, bool CanToggle)
{
    public const int MaxChanges = 20;
    public const int MaxEntries = 300;

    /// <param name="isExpanded">True to display the unchanged files as well.</param>
    public static IndexSummary Create(ImmutableArray<IndexEntry> index, IndexContent content, bool isExpanded)
    {
        var changed = content.Changes.Select(change => change.Path).ToHashSet();
        var isChange = index.ToLookup(entry => entry.Stage > 0 || entry.IntentToAdd || changed.Contains(entry.Path));
        var (changes, others) = (isChange[true].ToList(), isChange[false].ToList());
        var shownChanges = changes.Take(isExpanded ? MaxEntries : MaxChanges).ToList();
        var shownOthers = isExpanded ? others.Take(MaxEntries - shownChanges.Count).ToList() : [];
        var summaries = ImmutableArray.CreateBuilder<string>();
        if (changes.Count > shownChanges.Count) summaries.Add(Describe(changes.Count - shownChanges.Count, "more staged"));
        if (others.Count > shownOthers.Count)
            summaries.Add(Describe(others.Count - shownOthers.Count, content.IsComplete ? shownOthers.Count > 0 ? "more unchanged" : "unchanged" : "other"));
        return new IndexSummary([.. shownChanges.Concat(shownOthers).Select(entry => (GetName(entry), entry))], summaries.ToImmutable(),
            isExpanded, others.Count > 0 || changes.Count > MaxChanges);

        static string Describe(int count, string kind) => $"{count} {kind} {(count == 1 ? "file" : "files")}";
    }

    /// <summary>During a conflict the index contains up to three versions of a file.</summary>
    private static string GetName(IndexEntry entry) => entry.Path + entry.Stage switch { 1 => " (base)", 2 => " (ours)", 3 => " (theirs)", _ => "" };
}

/// <summary>What is displayed in addition to the commits.</summary>
public sealed record ObjectSelection
{
    /// <summary>Commits whose root tree is displayed.</summary>
    public ImmutableHashSet<ObjectId> Commits { get; init; } = [];

    /// <summary>If there are exactly two, their objects are compared.</summary>
    public ImmutableArray<ObjectId> ComparedCommits { get; init; } = [];

    /// <summary>Trees whose entries are displayed, in addition to the root trees.</summary>
    public ImmutableHashSet<ObjectId> ExpandedTrees { get; init; } = [];

    /// <summary>If it is not null, all trees except these are expanded.</summary>
    public ImmutableHashSet<ObjectId>? CollapsedTrees { get; init; }

    /// <summary>Annotated tags by the commit they refer to.</summary>
    public ILookup<ObjectId, ObjectId> Tags { get; init; } = Array.Empty<ObjectId>().ToLookup(id => id);

    /// <summary>Null if the index is not displayed.</summary>
    public IndexSummary? Index { get; init; }

    public ImmutableDictionary<ObjectId, ObjectType> Dangling { get; init; } = ImmutableDictionary<ObjectId, ObjectType>.Empty;

    /// <summary>
    /// True if the objects have an area of their own below the history. The distances of the commits do not change then,
    /// and all vertical positions of the objects begin at 0.
    /// </summary>
    public bool AreBelowHistory { get; init; }
}

/// <summary>
/// Arrangement of trees and blobs beside or below the commits. Lanes and order of the commits do not change,
/// only the distance between commits can grow.
/// </summary>
public sealed class ObjectLayout
{
    public const int MaxDangling = 50;

    private const double BlockDistance = 0.5;

    /// <summary>Comparing larger commits would take too long.</summary>
    private const int MaxComparedObjects = 100_000;

    private ObjectLayout(
        ImmutableArray<double> commitPositions, ImmutableArray<ObjectNode> nodes, ImmutableArray<ObjectEdge> edges, ImmutableArray<TagEdge> tags,
        double? danglingPosition, int hiddenDangling)
    {
        CommitPositions = commitPositions;
        Nodes = nodes;
        Edges = edges;
        Tags = tags;
        DanglingPosition = danglingPosition;
        HiddenDangling = hiddenDangling;
        ObjectsHeight = nodes.Select(node => node.Y).Concat(edges.Select(edge => edge.Y)).DefaultIfEmpty(-1).Max() + 1;
        Height = Math.Max(commitPositions.LastOrDefault() + 1, ObjectsHeight);
    }

    /// <summary>Vertical position for every row of the history layout.</summary>
    public ImmutableArray<double> CommitPositions { get; }

    public ImmutableArray<ObjectNode> Nodes { get; }
    public ImmutableArray<ObjectEdge> Edges { get; }
    public ImmutableArray<TagEdge> Tags { get; }

    /// <summary>Position of the heading above the dangling objects, null if there are none.</summary>
    public double? DanglingPosition { get; }

    /// <summary>Number of dangling objects that are not displayed because there are too many.</summary>
    public int HiddenDangling { get; }

    public double Height { get; }

    /// <summary>Height without the commits, 0 if there are no objects.</summary>
    public double ObjectsHeight { get; }

    /// <param name="readTree">Returns null if the tree is missing.</param>
    public static ObjectLayout Create(HistoryLayout history, ObjectSelection selection, Func<ObjectId, Tree?> readTree) =>
        new Builder(selection, readTree).Build(history);

    private sealed class Builder(ObjectSelection selection, Func<ObjectId, Tree?> readTree)
    {
        private sealed class Node(ObjectNodeKind kind, ObjectId? id, double y, bool isDangling = false)
        {
            public ObjectNodeKind Kind => kind;
            public ObjectId? Id => id;
            public double Y => y;
            public bool IsDangling => isDangling;
            public bool IsExpanded { get; set; }
            public bool CanToggle { get; set; }
            public string? Text { get; init; }
            public int Column { get; set; }
            public int OpenSources { get; set; }
        }

        private sealed record Edge(CommitNode? Commit, Node? Source, Node Target, string Name, double Y);

        private readonly Dictionary<ObjectId, Node> _objects = [];
        private readonly List<Node> _nodes = [];
        private readonly List<Edge> _edges = [];
        private readonly List<(Node Tag, CommitNode Commit)> _tags = [];

        public ObjectLayout Build(HistoryLayout history)
        {
            double nextFree = 0;
            var positions = ImmutableArray.CreateBuilder<double>(history.Nodes.Length);
            foreach (var commit in history.Nodes)
            {
                double row = positions.Count == 0 ? 0 : positions[^1] + 1;
                // A section represents several commits, so nobody could see to which one the tree belongs.
                if (commit.Kind != CommitNodeKind.Section && selection.Commits.Contains(commit.Commit.Id))
                {
                    // The root tree is placed beside its commit, below the objects of the previous commits.
                    var y = selection.AreBelowHistory ? nextFree : Math.Max(row, nextFree);
                    if (!selection.AreBelowHistory) row = y;
                    nextFree = AddEntry(commit, null, commit.Commit.Tree, ObjectNodeKind.Tree, "", y, isRoot: true);
                    // Below the root tree there is always room for the tags, because all entries are on the right of it.
                    nextFree = Math.Max(nextFree, AddTags(commit, y + 1)) + BlockDistance;
                }
                positions.Add(row);
            }
            // The index comes afterwards, otherwise it would move the selected commit.
            if (selection.Index is { } index) nextFree = AddIndex(index, nextFree) + BlockDistance;
            var dangling = selection.Dangling.Where(pair => !_objects.ContainsKey(pair.Key)).OrderBy(pair => pair.Value).ThenBy(pair => pair.Key).ToList();
            AddDanglingObjects(dangling.Take(MaxDangling), nextFree + 1);
            AssignColumns();

            var compared = FindComparedObjects(history);
            var nodes = _nodes.ToDictionary(node => node, node => new ObjectNode(
                node.Kind, node.Id, node.Column, node.Y, node.IsExpanded, node.IsDangling, node.CanToggle, GetUse(node.Id, compared), node.Text));
            return new ObjectLayout(positions.ToImmutable(), [.. _nodes.Select(node => nodes[node])],
                [.. _edges.Select(edge => new ObjectEdge(edge.Commit, edge.Source is null ? null : nodes[edge.Source], nodes[edge.Target], edge.Name, edge.Y))],
                [.. _tags.Select(tag => new TagEdge(nodes[tag.Tag], tag.Commit))],
                dangling.Count == 0 ? null : nextFree, Math.Max(0, dangling.Count - MaxDangling));
        }

        private double AddTags(CommitNode commit, double y)
        {
            foreach (var id in selection.Tags[commit.Commit.Id].Distinct())
            {
                if (_objects.ContainsKey(id)) continue;
                var tag = new Node(ObjectNodeKind.Tag, id, y++);
                _objects.Add(id, tag);
                _nodes.Add(tag);
                _tags.Add((tag, commit));
            }
            return y;
        }

        private double AddIndex(IndexSummary summary, double y)
        {
            var index = new Node(ObjectNodeKind.Index, null, y) { IsExpanded = summary.IsExpanded, CanToggle = summary.CanToggle };
            _nodes.Add(index);
            var next = y;
            foreach (var (name, entry) in summary.Entries) next = AddEntry(null, index, entry.Id, GetKind(entry.Mode), name, next);
            foreach (var text in summary.Summaries)
            {
                var node = new Node(ObjectNodeKind.Summary, null, next) { Text = text };
                _nodes.Add(node);
                _edges.Add(new Edge(null, index, node, "", next++));
            }
            return Math.Max(next, y + 1);
        }

        private static ObjectNodeKind GetKind(int mode) => (mode >> 12) switch
        {
            4 => ObjectNodeKind.Tree,
            0xE => ObjectNodeKind.Submodule,
            _ => ObjectNodeKind.Blob
        };

        /// <returns>The next free vertical position.</returns>
        private double AddEntry(CommitNode? commit, Node? source, ObjectId id, ObjectNodeKind kind, string name, double y, bool isRoot = false)
        {
            if (_objects.TryGetValue(id, out var node))
            {
                // Every object is displayed once, further references only add an edge.
                _edges.Add(new Edge(commit, source, node, name, y));
                if (!isRoot || node.Kind != ObjectNodeKind.Tree) return y + 1;
                node.CanToggle = false;
                return node.IsExpanded ? y + 1 : Math.Max(y + 1, Expand(node, y));
            }
            node = new Node(kind, id, y) { CanToggle = kind == ObjectNodeKind.Tree && !isRoot };
            _objects.Add(id, node);
            _nodes.Add(node);
            _edges.Add(new Edge(commit, source, node, name, y));
            var isExpanded = isRoot || (selection.CollapsedTrees is { } collapsed ? !collapsed.Contains(id) : selection.ExpandedTrees.Contains(id));
            return kind == ObjectNodeKind.Tree && isExpanded ? Expand(node, y) : y + 1;
        }

        private double Expand(Node node, double y)
        {
            node.IsExpanded = true;
            if (readTree(node.Id!.Value) is not { Entries.IsEmpty: false } tree) return y + 1;
            foreach (var entry in tree.Entries) y = AddEntry(null, node, entry.Id, GetKind(entry.Mode), entry.Name, y);
            return y;
        }

        private void AddDanglingObjects(IEnumerable<KeyValuePair<ObjectId, ObjectType>> objects, double y)
        {
            foreach (var (id, type) in objects)
            {
                var kind = type switch { ObjectType.Tree => ObjectNodeKind.Tree, ObjectType.Tag => ObjectNodeKind.Tag, _ => ObjectNodeKind.Blob };
                _nodes.Add(new Node(kind, id, y++, isDangling: true));
            }
        }

        /// <summary>The column is the length of the longest path, so all edges lead from left to right.</summary>
        private void AssignColumns()
        {
            var edges = _edges.Where(edge => edge.Source is not null).ToLookup(edge => edge.Source!);
            foreach (var edge in edges.SelectMany(group => group)) edge.Target.OpenSources++;
            var ready = new Stack<Node>(_nodes.Where(node => node.OpenSources == 0));
            while (ready.TryPop(out var node))
            {
                foreach (var edge in edges[node])
                {
                    edge.Target.Column = Math.Max(edge.Target.Column, node.Column + 1);
                    if (--edge.Target.OpenSources == 0) ready.Push(edge.Target);
                }
            }
        }

        /// <returns>All objects of the older and of the newer commit, null if nothing is compared.</returns>
        private (HashSet<ObjectId> Older, HashSet<ObjectId> Newer)? FindComparedObjects(HistoryLayout history)
        {
            if (selection.ComparedCommits is not [var a, var b] || !history.ById.TryGetValue(a, out var first) || !history.ById.TryGetValue(b, out var second)) return null;
            if (first.Row > second.Row) (first, second) = (second, first);
            return FindObjects(second.Commit) is { } older && FindObjects(first.Commit) is { } newer ? (older, newer) : null;
        }

        private HashSet<ObjectId>? FindObjects(Commit commit)
        {
            var result = new HashSet<ObjectId> { commit.Tree };
            var pending = new Stack<ObjectId>(result);
            while (pending.TryPop(out var id))
            {
                foreach (var entry in readTree(id)?.Entries ?? [])
                    if (result.Add(entry.Id) && entry.IsTree) pending.Push(entry.Id);
                if (result.Count > MaxComparedObjects) return null;
            }
            return result;
        }

        private static ObjectUse GetUse(ObjectId? id, (HashSet<ObjectId> Older, HashSet<ObjectId> Newer)? compared)
        {
            if (id is not { } value || compared is not var (older, newer)) return ObjectUse.Unknown;
            return (older.Contains(value), newer.Contains(value)) switch
            {
                (true, true) => ObjectUse.Both,
                (false, true) => ObjectUse.OnlyNewer,
                (true, false) => ObjectUse.OnlyOlder,
                _ => ObjectUse.Unknown
            };
        }
    }
}
