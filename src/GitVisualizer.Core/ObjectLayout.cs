using System.Collections.Immutable;

namespace GitVisualizer.Core;

public enum ObjectNodeKind { Index, Tree, Blob, Tag, Submodule }

/// <param name="Id">Null for the index, which is not an object.</param>
/// <param name="Column">Horizontal position beside the commits.</param>
/// <param name="Y">Vertical position in rows.</param>
public sealed record ObjectNode(ObjectNodeKind Kind, ObjectId? Id, int Column, double Y, bool IsExpanded, bool IsDangling);

/// <param name="Commit">Commit that refers to its root tree, null for entries of trees and the index.</param>
/// <param name="Y">
/// Vertical position of the name. Every edge has its own position, so names never overlap
/// even if several edges lead to the same object.
/// </param>
public sealed record ObjectEdge(CommitNode? Commit, ObjectNode? Source, ObjectNode Target, string Name, double Y);

/// <summary>What is displayed in addition to the commits.</summary>
public sealed record ObjectSelection
{
    /// <summary>Commits whose root tree is displayed.</summary>
    public ImmutableHashSet<ObjectId> Commits { get; init; } = [];

    /// <summary>Trees whose entries are displayed, in addition to the root trees.</summary>
    public ImmutableHashSet<ObjectId> ExpandedTrees { get; init; } = [];

    public ImmutableArray<IndexEntry> Index { get; init; } = [];
    public ImmutableDictionary<ObjectId, ObjectType> Dangling { get; init; } = ImmutableDictionary<ObjectId, ObjectType>.Empty;

    public bool IsEmpty => Commits.IsEmpty && Index.IsEmpty && Dangling.IsEmpty;
}

/// <summary>
/// Arrangement of trees and blobs beside the commits. Lanes and order of the commits do not change,
/// only the distance between commits can grow.
/// </summary>
public sealed class ObjectLayout
{
    private const double BlockDistance = 0.5;

    private ObjectLayout(ImmutableArray<double> commitPositions, ImmutableArray<ObjectNode> nodes, ImmutableArray<ObjectEdge> edges, double? danglingPosition)
    {
        CommitPositions = commitPositions;
        Nodes = nodes;
        Edges = edges;
        DanglingPosition = danglingPosition;
        Height = Math.Max(commitPositions.LastOrDefault(), nodes.Select(node => node.Y).Concat(edges.Select(edge => edge.Y)).DefaultIfEmpty(0).Max()) + 1;
    }

    /// <summary>Vertical position for every row of the history layout.</summary>
    public ImmutableArray<double> CommitPositions { get; }

    public ImmutableArray<ObjectNode> Nodes { get; }
    public ImmutableArray<ObjectEdge> Edges { get; }

    /// <summary>Position of the heading above the dangling objects, null if there are none.</summary>
    public double? DanglingPosition { get; }

    public double Height { get; }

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
            public int Column { get; set; }
            public int OpenSources { get; set; }
        }

        private sealed record Edge(CommitNode? Commit, Node? Source, Node Target, string Name, double Y);

        private readonly Dictionary<ObjectId, Node> _objects = [];
        private readonly List<Node> _nodes = [];
        private readonly List<Edge> _edges = [];

        public ObjectLayout Build(HistoryLayout history)
        {
            var nextFree = AddIndex();
            var positions = ImmutableArray.CreateBuilder<double>(history.Nodes.Length);
            foreach (var commit in history.Nodes)
            {
                double y = positions.Count == 0 ? 0 : positions[^1] + 1;
                if (selection.Commits.Contains(commit.Commit.Id))
                {
                    // The root tree is placed beside its commit, below the objects of the previous commits.
                    y = Math.Max(y, nextFree);
                    nextFree = AddEntry(commit, null, commit.Commit.Tree, ObjectNodeKind.Tree, "", y, isRoot: true) + BlockDistance;
                }
                positions.Add(y);
            }
            double? danglingPosition = selection.Dangling.IsEmpty ? null : nextFree;
            AddDanglingObjects(nextFree + 1);
            AssignColumns();

            var nodes = _nodes.ToDictionary(node => node,
                node => new ObjectNode(node.Kind, node.Id, node.Column, node.Y, node.IsExpanded, node.IsDangling));
            return new ObjectLayout(positions.ToImmutable(), [.. _nodes.Select(node => nodes[node])],
                [.. _edges.Select(edge => new ObjectEdge(edge.Commit, edge.Source is null ? null : nodes[edge.Source], nodes[edge.Target], edge.Name, edge.Y))],
                danglingPosition);
        }

        private double AddIndex()
        {
            if (selection.Index.IsEmpty) return 0;
            var index = new Node(ObjectNodeKind.Index, null, 0) { IsExpanded = true };
            _nodes.Add(index);
            double y = 0;
            foreach (var entry in selection.Index)
                y = AddEntry(null, index, entry.Id, GetKind(entry.Mode), entry.Path, y);
            return y + BlockDistance;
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
                return isRoot && !node.IsExpanded ? Math.Max(y + 1, Expand(node, y)) : y + 1;
            }
            node = new Node(kind, id, y);
            _objects.Add(id, node);
            _nodes.Add(node);
            _edges.Add(new Edge(commit, source, node, name, y));
            return kind == ObjectNodeKind.Tree && (isRoot || selection.ExpandedTrees.Contains(id)) ? Expand(node, y) : y + 1;
        }

        private double Expand(Node node, double y)
        {
            node.IsExpanded = true;
            if (readTree(node.Id!.Value) is not { Entries.IsEmpty: false } tree) return y + 1;
            foreach (var entry in tree.Entries) y = AddEntry(null, node, entry.Id, GetKind(entry.Mode), entry.Name, y);
            return y;
        }

        private void AddDanglingObjects(double y)
        {
            foreach (var (id, type) in selection.Dangling.OrderBy(pair => pair.Value).ThenBy(pair => pair.Key))
            {
                if (_objects.ContainsKey(id)) continue;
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
    }
}
