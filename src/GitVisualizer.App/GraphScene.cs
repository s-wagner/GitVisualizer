using System.Globalization;
using Avalonia;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Creates formatted texts and keeps them, because measuring is slow.</summary>
internal sealed class TextCache
{
    public const double FontSize = 13;
    private const int MaxCount = 20_000;

    private static readonly Typeface Font = new("Inter, Segoe UI, sans-serif");
    private static readonly Typeface HashFont = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    private readonly Dictionary<(string, IBrush, bool, double), FormattedText> _texts = [];

    /// <param name="maxWidth">The text is centered and divided into at most two lines, 0 for a single line of any width.</param>
    public FormattedText Get(string text, IBrush brush, bool isHash = false, double maxWidth = 0)
    {
        if (_texts.TryGetValue((text, brush, isHash, maxWidth), out var result)) return result;
        if (_texts.Count > MaxCount) _texts.Clear();
        // Control characters from the repository must not influence the layout.
        var safe = string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c));
        result = new FormattedText(safe, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, isHash ? HashFont : Font, FontSize, brush);
        if (maxWidth > 0)
        {
            result.MaxTextWidth = maxWidth;
            result.MaxLineCount = 2;
            result.Trimming = TextTrimming.CharacterEllipsis;
            result.TextAlignment = TextAlignment.Center;
        }
        return _texts[(text, brush, isHash, maxWidth)] = result;
    }
}

/// <summary>All shapes for one content in their final positions, for the vertical or the horizontal arrangement.</summary>
internal sealed class GraphScene
{
    public const double RowHeight = 34;
    public const double CommitRadius = 7;

    private const double LaneWidth = 24;
    private const double LeftMargin = 24;
    private const double TopMargin = 28;
    private const double UnbornHeight = 34;
    private const double ColumnWidth = 118;
    private const double LabelHeight = 24;
    private const double LaneTextHeight = 72;
    private const int MaxSubjectLength = 60;
    private const int MaxLabelLength = 60;
    private const double ObjectWidth = 130;
    private const double ObjectHeight = 24;
    private const double NameWidth = 170;

    public static readonly IBrush TextBrush = Brush("#1F2328");
    private static readonly IBrush PaleTextBrush = Brush("#656D76");
    private static readonly IBrush UnreachableBrush = Brush("#AFB8C1");
    private static readonly IBrush AncestorBrush = Brush("#B6D4FE");
    private static readonly IPen SelectionPen = new Pen(Brush("#0550AE"), 2.5);
    private static readonly IPen UnreachableSelectionPen = new Pen(Brush("#0550AE"), 2.5, DashStyle.Dash);
    private static readonly IPen NodePen = new Pen(Brushes.White, 1.5);
    private static readonly IPen ObjectPen = new Pen(Brush("#57606A"), 1.2);
    private static readonly IPen DashedPen = new Pen(Brush("#656D76"), 1.2, DashStyle.Dash);

    /// <summary>Okabe-Ito palette, which can be distinguished with common color vision deficiencies.</summary>
    private static readonly IBrush[] LaneBrushes =
        [Brush("#0072B2"), Brush("#D55E00"), Brush("#009E73"), Brush("#CC79A7"), Brush("#B8860B"), Brush("#3A9BD1"), Brush("#555555")];

    // The kinds differ in shape and border, not only in color.
    private static readonly LabelStyle HeadStyle = new(Brushes.White, TextBrush, null, 9);
    private static readonly LabelStyle OtherHeadStyle = new(TextBrush, Brushes.White, new Pen(TextBrush, 1.2, DashStyle.Dash), 9);
    private static readonly LabelStyle BranchStyle = new(TextBrush, Brush("#D4EDDA"), new Pen(Brush("#1A7F37"), 1.5), 3);
    private static readonly LabelStyle UnbornStyle = new(TextBrush, Brushes.White, new Pen(Brush("#1A7F37"), 1.5, DashStyle.Dash), 3);
    private static readonly LabelStyle RemoteStyle = new(TextBrush, Brushes.White, new Pen(Brush("#0550AE"), 1.5, DashStyle.Dash), 3);
    private static readonly LabelStyle TagStyle = new(TextBrush, Brush("#FFF3C4"), new Pen(Brush("#7D4E00"), 1), 9);
    private static readonly LabelStyle AnnotatedTagStyle = new(TextBrush, Brush("#FFF3C4"), new Pen(Brush("#7D4E00"), 2.2), 9);
    private static readonly LabelStyle OtherRefStyle = new(TextBrush, Brush("#EAEEF2"), new Pen(Brush("#57606A"), 1), 0);
    private static readonly LabelStyle StashStyle = new(TextBrush, Brush("#EADCF8"), new Pen(Brush("#6639BA"), 1), 0);
    private static readonly LabelStyle NoticeStyle = new(Brush("#7A2E00"), Brush("#FFF1E5"), new Pen(Brush("#BC4C00"), 1, DashStyle.Dot), 0);

    // Elements with the same key in two scenes represent the same thing, so one can be moved to the position of the other.

    /// <param name="Key">Null if the line cannot be identified in another scene.</param>
    /// <param name="Points">Start followed by three points for each Bézier curve.</param>
    /// <param name="Style">Lines with the same value look the same except for their position.</param>
    public sealed record Line(object? Key, Point[] Points, Geometry Geometry, IPen Pen, object Style, IBrush? ArrowBrush, Vector Direction, Geometry? Arrow, Rect Bounds);

    /// <param name="Key">Null if the text cannot be identified in another scene.</param>
    /// <param name="Commit">The commit beside which the text is displayed.</param>
    /// <param name="Target">Element that is selected by a click, null if the text belongs to its commit.</param>
    public sealed record Label(object? Key, ObjectId? Commit, FormattedText Text, Point Position, Rect Bounds, LabelStyle? Style, Selection? Target, bool IsSelected);

    public sealed record LabelStyle(IBrush Text, IBrush? Fill, IPen? Border, double Radius);
    public sealed record Node(Point Center, CommitNode Commit, IBrush Fill, IPen Pen, IBrush? Halo);
    public sealed record Box(Rect Bounds, IBrush Fill, IPen Pen, double Radius, ObjectNode Node);

    /// <param name="PointsToBranch">True for a HEAD that points to the branch before it, all others point to the commit.</param>
    private sealed record RefLabel(string Text, LabelStyle Style, Selection Target, bool PointsToBranch = false);

    private readonly GraphContent _content;
    private readonly TextCache _texts;
    private readonly bool _isHorizontal;
    private readonly double _top;
    private readonly double[] _laneY = [];
    private readonly ILookup<ObjectId, Ref> _refs;
    private double _objectsLeft;
    private ObjectId? _owner;
    private int _ownerTextCount;

    public GraphScene(GraphContent content, TextCache texts)
    {
        _content = content;
        _texts = texts;
        _isHorizontal = content.View.IsHorizontal;
        var head = content.State.Head;
        var isUnborn = head is { Branch: not null, Target: null };
        _top = isUnborn ? UnbornHeight : 0;
        _refs = content.State.Refs
            // The current branch is always displayed because HEAD points to it.
            .Where(r => r.Peeled is not null && r.Kind != RefKind.Stash && (!content.View.HiddenRefs.Contains(r.Kind) || r.Name == head.Branch))
            .OrderBy(r => r.Name == head.Branch ? -1 : (int)r.Kind).ThenBy(r => r.Name, StringComparer.Ordinal)
            .ToLookup(r => r.Peeled!.Value);

        if (isUnborn) AddUnbornBranch(head.Branch!);
        var labels = content.History.Nodes.Select(GetRefLabels).ToList();
        if (_isHorizontal) _laneY = ArrangeLanes(labels);
        foreach (var edge in content.History.Edges) AddCommitEdge(edge);
        _objectsLeft = TextLeft;
        foreach (var node in content.History.Nodes) AddCommit(node, labels[node.Row]);
        _objectsLeft += 70;
        _owner = null;
        if (!_isHorizontal) AddObjects(content.Objects);

        Extent = _isHorizontal
            ? new Size(TotalWidth, _laneY.LastOrDefault(_top) + LaneTextHeight)
            : new Size(Boxes.Select(box => box.Bounds.Right).Append(_objectsLeft).Max() + 20, GetY(content.Objects.Height));
    }

    public List<Line> Lines { get; } = [];
    public List<Label> Labels { get; } = [];
    public List<Node> Nodes { get; } = [];
    public List<Box> Boxes { get; } = [];
    public Size Extent { get; }

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    private double TotalWidth => Math.Max(1, _content.History.Nodes.Length) * ColumnWidth;
    private double TextLeft => LeftMargin + _content.History.LaneCount * LaneWidth + 4;
    private double GetY(double row) => _top + TopMargin + row * RowHeight;

    /// <summary>Length of one step along the history.</summary>
    private double Step => _isHorizontal ? ColumnWidth : RowHeight;

    /// <summary>Position along the history, which grows from the newest to the oldest commit.</summary>
    private double GetAlong(int row) => _isHorizontal ? (row + 0.5) * ColumnWidth : GetY(_content.Objects.CommitPositions[row]);

    private double GetAcross(int lane) => _isHorizontal ? _laneY[lane] : LeftMargin + lane * LaneWidth;

    /// <summary>The newest commit is at the top or on the right.</summary>
    private Point ToPoint(double along, double across) => _isHorizontal ? new Point(TotalWidth - along, across) : new Point(across, along);

    /// <summary>Node of the selected commit, null if there is none or if it is not displayed.</summary>
    public Node? SelectedNode =>
        _content.SelectedCommit is { } id && _content.History.ById.TryGetValue(id, out var node) ? Nodes[node.Row] : null;

    /// <summary>Returns null if the commit is not displayed.</summary>
    public Point? FindCommit(ObjectId id) =>
        _content.History.ById.TryGetValue(id, out var node) ? ToPoint(GetAlong(node.Row), GetAcross(node.Lane)) : null;

    /// <summary>The area that belongs to a commit and reacts to clicks.</summary>
    public Rect GetCell(Point center) => _isHorizontal
        ? new Rect(center.X - ColumnWidth / 2 + 2, center.Y - 16, ColumnWidth - 4, LaneTextHeight)
        : new Rect(6, center.Y - 15, Math.Max(0, _objectsLeft - 70), 30);

    private double[] ArrangeLanes(List<List<RefLabel>> labels)
    {
        var result = new double[_content.History.LaneCount];
        var heights = _content.History.Nodes.GroupBy(node => node.Lane)
            .ToDictionary(lane => lane.Key, lane => lane.Max(node => labels[node.Row].Count) * LabelHeight);
        var y = _top;
        for (var lane = 0; lane < result.Length; lane++)
        {
            // Lanes without commits only need space for a line.
            y += heights.TryGetValue(lane, out var height) ? height + 20 : 24;
            result[lane] = y;
            if (heights.ContainsKey(lane)) y += LaneTextHeight;
        }
        return result;
    }

    /// <summary>All labels of a commit. Every HEAD directly follows the branch it points to.</summary>
    private List<RefLabel> GetRefLabels(CommitNode node)
    {
        var result = new List<RefLabel>();
        if (node.Kind == CommitNodeKind.Section) return result;
        var id = node.Commit.Id;
        var state = _content.State;
        if (node.Kind == CommitNodeKind.Stash)
            result.Add(new RefLabel($"stash@{{{state.Stashes.IndexOf(id)}}}", StashStyle, new CommitSelection(id)));
        if (state.Head is { IsDetached: true } head && head.Target == id) result.Add(CreateHeadLabel(null));
        foreach (var r in _refs[id])
        {
            result.Add(new RefLabel(GetText(r), GetStyle(r), new RefSelection(r.Name)));
            if (r.Name == state.Head.Branch) result.Add(CreateHeadLabel(null, pointsToBranch: true));
            result.AddRange(state.OtherWorktrees.Where(other => other.Head.Branch == r.Name).Select(other => CreateHeadLabel(other.Worktree, pointsToBranch: true)));
        }
        result.AddRange(state.OtherWorktrees.Where(other => other.Head.IsDetached && other.Head.Target == id).Select(other => CreateHeadLabel(other.Worktree)));
        return result;
    }

    private static RefLabel CreateHeadLabel(string? worktree, bool pointsToBranch = false) =>
        new(worktree is null ? "HEAD" : $"HEAD of {worktree}", worktree is null ? HeadStyle : OtherHeadStyle, new HeadSelection(worktree), pointsToBranch);

    private string GetText(Ref r)
    {
        if (!_content.Tracking.TryGetValue(r.Name, out var tracking) || !tracking.Exists) return r.ShortName;
        var ahead = tracking.Ahead > 0 ? $"  ↑{tracking.Ahead}" : "";
        var behind = tracking.Behind > 0 ? $"  ↓{tracking.Behind}" : "";
        return r.ShortName + ahead + behind;
    }

    private static LabelStyle GetStyle(Ref r) => r.Kind switch
    {
        RefKind.Branch => BranchStyle,
        RefKind.RemoteBranch => RemoteStyle,
        RefKind.Tag => r.IsAnnotatedTag ? AnnotatedTagStyle : TagStyle,
        _ => OtherRefStyle
    };

    private void AddUnbornBranch(string name)
    {
        const double y = 22;
        var x = AddLabel("HEAD", HeadStyle, LeftMargin + 5, y, new HeadSelection(null)) + 10;
        x = AddText("→", TextBrush, x, y) + 10;
        x = AddLabel(Ref.GetShortName(name), UnbornStyle, x, y, new HeadSelection(null)) + 12;
        AddText(_content.State.Commits.IsEmpty ? "No commits yet. The first commit creates this branch." : "This branch has no commits yet.", PaleTextBrush, x, y);
    }

    private void AddCommit(CommitNode node, List<RefLabel> refs)
    {
        (_owner, _ownerTextCount) = (node.Commit.Id, 0);
        var center = FindCommit(node.Commit.Id)!.Value;
        var brush = node.IsUnreachable ? UnreachableBrush : LaneBrushes[node.Lane % LaneBrushes.Length];
        var isSelected = _content.SelectedCommit is { } selected && _content.History.ById.GetValueOrDefault(selected) == node;
        Nodes.Add(new Node(center, node, node.IsUnreachable ? Brushes.White : brush,
            (isSelected, node.IsUnreachable) switch
            {
                (true, false) => SelectionPen,
                (true, true) => UnreachableSelectionPen,
                (false, true) => DashedPen,
                _ => NodePen
            },
            _content.Ancestors.Contains(node.Commit.Id) ? AncestorBrush : null));

        var textBrush = node.IsUnreachable ? PaleTextBrush : TextBrush;
        if (_isHorizontal) AddHorizontalTexts(node, center, textBrush, refs);
        else AddVerticalTexts(node, center.Y, textBrush, refs);
    }

    private static string GetSubject(Commit commit) => commit.Subject.Length == 0 ? "(no message)" : Shorten(commit.Subject, MaxSubjectLength);

    private static string Shorten(string text, int length) => text.Length > length ? text[..(length - 1)] + "…" : text;

    /// <summary>Explains why the history ends although the commit has parents.</summary>
    private string? GetNotice(Commit commit) =>
        _content.State.ShallowCommits.Contains(commit.Id) ? "older history is not in this shallow clone"
        : commit.Parents.Any(_content.State.MissingCommits.Contains) ? "parent is missing"
        : null;

    private void AddVerticalTexts(CommitNode node, double y, IBrush textBrush, List<RefLabel> refs)
    {
        double x;
        if (node.Kind == CommitNodeKind.Section)
        {
            x = AddText($"{node.Section.Length} commits, click to show them", PaleTextBrush, TextLeft, y);
        }
        else
        {
            x = AddText(node.Commit.Id.ToShortString(), PaleTextBrush, TextLeft, y, isHash: true) + 10;
            x = AddText(GetSubject(node.Commit), textBrush, x, y) + 8;
            for (var i = 0; i < refs.Count; i++)
            {
                // One arrow is sufficient for all refs of the commit. Another one would look as if a ref pointed to its neighbor.
                x = i == 0 || refs[i].PointsToBranch ? AddText("←", PaleTextBrush, x, y) + 8 : x + 10;
                x = AddLabel(refs[i].Text, refs[i].Style, x, y, refs[i].Target) + 11;
            }
        }
        if (GetNotice(node.Commit) is { } notice) x = AddLabel(notice, NoticeStyle, x + 8, y, null) + 11;
        _objectsLeft = Math.Max(_objectsLeft, x);
    }

    private void AddHorizontalTexts(CommitNode node, Point center, IBrush textBrush, List<RefLabel> refs)
    {
        const double width = ColumnWidth - 12;
        if (node.Kind == CommitNodeKind.Section)
        {
            AddBlock($"{node.Section.Length} commits, click to show", PaleTextBrush, 12);
            return;
        }
        var hash = _texts.Get(node.Commit.Id.ToShortString(), PaleTextBrush, isHash: true);
        AddShape(hash, new Point(center.X - hash.Width / 2, center.Y + 10), null, null);
        if (GetNotice(node.Commit) is { } notice) AddBlock(notice, NoticeStyle.Text, 27);
        else AddBlock(GetSubject(node.Commit), textBrush, 27);

        // The labels are stacked above the commit, so HEAD is above its branch.
        var y = center.Y - 24;
        foreach (var label in refs)
        {
            var text = Fit(label);
            AddShape(text, new Point(center.X - text.Width / 2, y - text.Height / 2), label.Style, label.Target);
            y -= LabelHeight;
        }

        void AddBlock(string text, IBrush brush, double offset) =>
            AddShape(_texts.Get(text, brush, maxWidth: width), new Point(center.X - width / 2, center.Y + offset), null, null);

        FormattedText Fit(RefLabel label)
        {
            var text = _texts.Get(label.PointsToBranch ? label.Text + " ↓" : label.Text, label.Style.Text);
            // The beginning is often the same for many branches, so the middle is omitted.
            for (var length = Math.Min(label.Text.Length - 1, 30); text.Width > width && length > 4; length--)
                text = _texts.Get($"{label.Text[..(length / 2)]}…{label.Text[^(length - length / 2)..]}", label.Style.Text);
            return text;
        }
    }

    /// <returns>The right end of the text.</returns>
    private double AddText(string text, IBrush brush, double x, double y, bool isHash = false) =>
        AddCentered(_texts.Get(text, brush, isHash), x, y, null, null);

    private double AddLabel(string text, LabelStyle style, double x, double y, Selection? target) =>
        AddCentered(_texts.Get(Shorten(text, MaxLabelLength), style.Text), x, y, style, target);

    private double AddCentered(FormattedText text, double x, double y, LabelStyle? style, Selection? target)
    {
        AddShape(text, new Point(x, y - text.Height / 2), style, target);
        return x + text.Width;
    }

    private void AddShape(FormattedText text, Point position, LabelStyle? style, Selection? target)
    {
        var width = double.IsFinite(text.MaxTextWidth) && text.MaxTextWidth > 0 ? Math.Max(text.MaxTextWidth, text.Width) : text.Width;
        var bounds = new Rect(position, new Size(width, text.Height));
        if (style is not null) bounds = bounds.Inflate(new Thickness(5, 1));
        // The branch that does not exist yet has the same target as HEAD. With the first commit it becomes a normal branch.
        object? key = style == UnbornStyle ? new RefSelection(_content.State.Head.Branch!) : target is not null ? target : _owner is { } owner ? (owner, _ownerTextCount++) : null;
        Labels.Add(new Label(key, _owner, text, position, bounds, style, target, target is not null && target == _content.Selection));
    }

    private void AddCommitEdge(CommitEdge edge)
    {
        var brush = edge.Child.IsUnreachable ? UnreachableBrush : LaneBrushes[(edge.ParentIndex == 0 ? edge.Child.Lane : edge.Lane) % LaneBrushes.Length];
        var isHighlighted = _content.Ancestors.Contains(edge.Child.Commit.Id) && _content.Ancestors.Contains(edge.ParentId);
        // The line to the first parent is thicker than the lines to the other parents.
        var thickness = (edge.ParentIndex == 0 ? 2.5 : 1.3) + (isHighlighted ? 1.5 : 0);
        var pen = new Pen(brush, thickness, edge.Child.IsUnreachable ? DashStyle.Dash : null);
        var key = (edge.Child.Commit.Id, edge.ParentId, edge.ParentIndex);
        var style = (brush, thickness, HasParent: edge.Parent is not null);
        var direction = _isHorizontal ? new Vector(-1, 0) : new Vector(0, 1);
        var start = GetAlong(edge.Child.Row);
        var startLane = GetAcross(edge.Child.Lane);
        if (edge.Parent is not { } parent)
        {
            // A short dotted line shows that the history continues although the parent is not displayed.
            var (from, to) = (ToPoint(start, startLane), ToPoint(start + RowHeight * 0.75, startLane));
            Lines.Add(CreateLine(key, [from, from, to, to], new Pen(brush, 2, DashStyle.Dot), style, null, direction));
            return;
        }

        var end = GetAlong(parent.Row);
        var endLane = GetAcross(parent.Lane);
        var lane = GetAcross(edge.Lane);
        var (first, last) = (ToPoint(start, startLane), ToPoint(end, endLane));
        Point[] points;
        if (parent.Row == edge.Child.Row + 1)
        {
            // Empty curves at both ends allow to transform it into a longer line.
            var middle = (start + end) / 2;
            points = [first, first, first, first, ToPoint(middle, startLane), ToPoint(middle, endLane), last, last, last, last];
        }
        else
        {
            var (top, bottom) = (ToPoint(start + Step, lane), ToPoint(end - Step, lane));
            points =
            [
                first, ToPoint(start + Step / 2, startLane), ToPoint(start + Step / 2, lane), top, top, bottom, bottom,
                ToPoint(end - Step / 2, lane), ToPoint(end - Step / 2, endLane), last
            ];
        }
        Lines.Add(CreateLine(key, points, pen, style, brush, direction));
    }

    /// <param name="arrowBrush">Null for a line without an arrow.</param>
    public static Line CreateLine(object? key, Point[] points, IPen pen, object style, IBrush? arrowBrush, Vector direction)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], false);
            for (var i = 1; i < points.Length; i += 3)
                if (points[i + 2] != points[i - 1]) context.CubicBezierTo(points[i], points[i + 1], points[i + 2]);
            context.EndFigure(false);
        }
        // Lines between commits end in the center of the node.
        var arrow = arrowBrush is null ? null : CreateArrow(points[^1] - (key is null ? default : direction * (CommitRadius + 1)), direction);
        return new Line(key, points, geometry, pen, style, arrowBrush, direction, arrow, geometry.Bounds);
    }

    private static StreamGeometry CreateArrow(Point tip, Vector direction)
    {
        var side = new Vector(-direction.Y, direction.X) * 4;
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(tip, true);
        context.LineTo(tip - direction * 8 + side);
        context.LineTo(tip - direction * 8 - side);
        context.EndFigure(true);
        return geometry;
    }

    private double GetColumnX(int column) => _objectsLeft + column * (ObjectWidth + NameWidth);

    private void AddObjects(ObjectLayout layout)
    {
        foreach (var edge in layout.Edges) AddObjectEdge(edge);
        foreach (var node in layout.Nodes)
        {
            var (name, fill, radius) = node.Kind switch
            {
                ObjectNodeKind.Index => ("Index", "#FFE8CC", 0.0),
                ObjectNodeKind.Tree => ($"{(node.IsExpanded ? "−" : "+")} tree {node.Id!.Value.ToShortString()}", "#DCE9F9", 0.0),
                ObjectNodeKind.Blob => ($"blob {node.Id!.Value.ToShortString()}", "#FFFFFF", 12.0),
                ObjectNodeKind.Tag => ($"tag {node.Id!.Value.ToShortString()}", "#FFF3C4", 6.0),
                _ => ($"commit {node.Id!.Value.ToShortString()}", "#EAEEF2", 4.0)
            };
            if (node.IsDangling && node.Kind == ObjectNodeKind.Tree) name = name[2..];
            var bounds = new Rect(GetColumnX(node.Column), GetY(node.Y) - ObjectHeight / 2, ObjectWidth, ObjectHeight);
            Boxes.Add(new Box(bounds, Brush(fill), node.IsDangling ? DashedPen : ObjectPen, radius, node));
            AddText(name, node.IsDangling ? PaleTextBrush : TextBrush, bounds.Left + 10, GetY(node.Y), isHash: node.Kind != ObjectNodeKind.Index);
        }
        if (layout.DanglingPosition is { } position) AddText("Unreachable objects", TextBrush, _objectsLeft, GetY(position));
    }

    private void AddObjectEdge(ObjectEdge edge)
    {
        var target = new Point(GetColumnX(edge.Target.Column), GetY(edge.Target.Y));
        var y = GetY(edge.Y);
        var brush = ObjectPen.Brush!;
        if (edge.Commit is not null)
        {
            // From the end of the commit text to the root tree.
            var left = _objectsLeft - 60;
            AddCurve(new Point(left, y), new Point(left + 20, y), target);
            return;
        }

        var source = new Point(GetColumnX(edge.Source!.Column) + ObjectWidth, GetY(edge.Source.Y));
        // The line passes its own free row up to the column of the target and only then turns to it.
        var nameEnd = new Point(Math.Max(source.X + NameWidth, target.X) - 34, y);
        AddCurve(source, new Point(source.X + 34, y), nameEnd, withArrow: false);
        AddCurve(nameEnd, nameEnd, target);
        AddShape(_texts.Get(Shorten(edge.Name, 18), TextBrush), new Point(source.X + 36, y - 17), null, null);

        void AddCurve(Point start, Point corner, Point end, bool withArrow = true)
        {
            var (before, after) = ((start.X + corner.X) / 2, (corner.X + end.X) / 2);
            Point[] points =
            [
                start, new Point(before, start.Y), new Point(before, corner.Y), corner, new Point(after, corner.Y), new Point(after, end.Y), end
            ];
            Lines.Add(CreateLine(null, points, ObjectPen, ObjectPen, withArrow ? brush : null, new Vector(1, 0)));
        }
    }
}
