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

    /// <summary>The objects beside the commits should be visible without scrolling.</summary>
    private const int MaxSubjectLengthWithObjects = 24;
    private const int MaxLabelLength = 60;
    private const double ObjectWidth = 130;
    private const double ObjectHeight = 24;
    private const double NameWidth = 170;

    /// <summary>Distance between lines that run side by side.</summary>
    private const double RouteDistance = 5;
    private const int MaxRoutes = 30;

    /// <summary>The dots of <see cref="DashStyle.Dot"/> have no length, so they are invisible without round ends.</summary>
    internal static readonly IDashStyle DottedStyle = new DashStyle([1, 1.5], 0);

    internal static readonly IPen SelectionPen = new Pen(Palette.Accent, 2.5);
    internal static readonly IPen UnreachableSelectionPen = new Pen(Palette.Accent, 2.5, DashStyle.Dash);
    internal static readonly IPen NodePen = new Pen(Palette.Background, 1.5);
    internal static readonly IPen ObjectPen = new Pen(Palette.PaleText, 1.2);
    internal static readonly IPen NewObjectPen = new Pen(Palette.BranchBorder, 2.2);
    internal static readonly IPen OldObjectPen = new Pen(Palette.NoticeBorder, 1.2);
    internal static readonly IPen DashedPen = new Pen(Palette.PaleText, 1.2, DashStyle.Dash);

    // The kinds differ in shape and border, not only in color.
    internal static readonly LabelStyle HeadStyle = new(Palette.Background, Palette.Text, null, 9);
    internal static readonly LabelStyle OtherHeadStyle = new(Palette.Text, Palette.Background, new Pen(Palette.Text, 1.2, DashStyle.Dash), 9);
    internal static readonly LabelStyle BranchStyle = new(Palette.Text, Palette.BranchFill, new Pen(Palette.BranchBorder, 1.5), 3);
    internal static readonly LabelStyle UnbornStyle = new(Palette.Text, Palette.Background, new Pen(Palette.BranchBorder, 1.5, DashStyle.Dash), 3);
    internal static readonly LabelStyle RemoteStyle = new(Palette.Text, Palette.Background, new Pen(Palette.Accent, 1.5, DashStyle.Dash), 3);
    internal static readonly LabelStyle TagStyle = new(Palette.Text, Palette.TagFill, new Pen(Palette.TagBorder, 1), 9);
    internal static readonly LabelStyle AnnotatedTagStyle = new(Palette.Text, Palette.TagFill, new Pen(Palette.TagBorder, 2.2), 9);
    internal static readonly LabelStyle OtherRefStyle = new(Palette.Text, Palette.OtherFill, new Pen(Palette.PaleText, 1), 0);
    internal static readonly LabelStyle StashStyle = new(Palette.Text, Palette.StashFill, new Pen(Palette.StashBorder, 1), 0);
    internal static readonly LabelStyle PinStyle = new(Palette.Text, Palette.Panel, new Pen(Palette.PaleText, 1, DottedStyle), 0);
    internal static readonly LabelStyle NoticeStyle = new(Palette.NoticeText, Palette.NoticeFill, new Pen(Palette.NoticeBorder, 1, DottedStyle), 0);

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
    private sealed record RefLabel(string Text, LabelStyle Style, Selection? Target, bool PointsToBranch = false);

    private readonly GraphContent _content;
    private readonly TextCache _texts;
    private readonly bool _isHorizontal;
    private readonly double _top;
    private readonly double[] _laneY = [];
    private readonly ILookup<ObjectId, Ref> _refs;
    private readonly double _objectWidth = ObjectWidth;
    private double _objectsLeft;
    private double _objectsTop;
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
        var historyHeight = _isHorizontal ? _laneY.LastOrDefault(_top) + LaneTextHeight : GetY(content.Objects.Height);
        _objectsTop = historyHeight;
        // A compared object needs room for an additional word.
        if (content.Objects.Nodes.Any(node => node.Use != ObjectUse.Unknown)) _objectWidth += 40;
        AddObjects(content.Objects);

        var right = Boxes.Select(box => box.Bounds.Right).DefaultIfEmpty(0).Max() + 20;
        Extent = _isHorizontal
            ? new Size(Boxes.Count == 0 ? TotalWidth : Math.Max(TotalWidth, right), Boxes.Count == 0 ? historyHeight : GetObjectY(content.Objects.ObjectsHeight))
            : new Size(Math.Max(right, _objectsLeft + 20), historyHeight);
    }

    public List<Line> Lines { get; } = [];
    public List<Label> Labels { get; } = [];
    public List<Node> Nodes { get; } = [];
    public List<Box> Boxes { get; } = [];
    public Size Extent { get; }

    /// <summary>Width of the history in the horizontal arrangement. The objects below can be wider.</summary>
    public double TotalWidth => Math.Max(1, _content.History.Nodes.Length) * ColumnWidth;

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
        if (_content.ObjectView.ShowObjects && _content.PinnedCommits.Contains(id)) result.Add(new RefLabel("pinned", PinStyle, null));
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
        x = AddText("→", Palette.Text, x, y) + 10;
        x = AddLabel(Ref.GetShortName(name), UnbornStyle, x, y, new HeadSelection(null)) + 12;
        AddText(_content.State.Commits.IsEmpty ? "No commits yet. The first commit creates this branch." : "This branch has no commits yet.", Palette.PaleText, x, y);
    }

    private void AddCommit(CommitNode node, List<RefLabel> refs)
    {
        (_owner, _ownerTextCount) = (node.Commit.Id, 0);
        var center = FindCommit(node.Commit.Id)!.Value;
        var brush = node.IsUnreachable ? Palette.Unreachable : Palette.Lanes[node.Lane % Palette.Lanes.Length];
        var isSelected = _content.SelectedCommit is { } selected && _content.History.ById.GetValueOrDefault(selected) == node;
        Nodes.Add(new Node(center, node, node.IsUnreachable ? Palette.Background : brush,
            (isSelected, node.IsUnreachable) switch
            {
                (true, false) => SelectionPen,
                (true, true) => UnreachableSelectionPen,
                (false, true) => DashedPen,
                _ => NodePen
            },
            _content.Ancestors.Contains(node.Commit.Id) ? Palette.Ancestor : null));

        var textBrush = node.IsUnreachable ? Palette.PaleText : Palette.Text;
        if (_isHorizontal) AddHorizontalTexts(node, center, textBrush, refs);
        else AddVerticalTexts(node, center.Y, textBrush, refs);
    }

    private string GetSubject(Commit commit) => commit.Subject.Length == 0 ? "(no message)"
        : Shorten(commit.Subject, _content.ObjectView.ShowObjects ? MaxSubjectLengthWithObjects : MaxSubjectLength);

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
            x = AddText($"{node.Section.Length} commits, click to show them", Palette.PaleText, TextLeft, y);
        }
        else
        {
            x = AddText(node.Commit.Id.ToShortString(), Palette.PaleText, TextLeft, y, isHash: true) + 10;
            x = AddText(GetSubject(node.Commit), textBrush, x, y) + 8;
            for (var i = 0; i < refs.Count; i++)
            {
                // One arrow is sufficient for all refs of the commit. Another one would look as if a ref pointed to its neighbor.
                x = (i == 0 || refs[i].PointsToBranch) && refs[i].Style != PinStyle ? AddText("←", Palette.PaleText, x, y) + 8 : x + 10;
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
            AddBlock($"{node.Section.Length} commits, click to show", Palette.PaleText, 12);
            return;
        }
        var hash = _texts.Get(node.Commit.Id.ToShortString(), Palette.PaleText, isHash: true);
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

    private void AddShape(FormattedText text, Point position, LabelStyle? style, Selection? target, object? key = null)
    {
        var width = double.IsFinite(text.MaxTextWidth) && text.MaxTextWidth > 0 ? Math.Max(text.MaxTextWidth, text.Width) : text.Width;
        var bounds = new Rect(position, new Size(width, text.Height));
        if (style is not null) bounds = bounds.Inflate(new Thickness(5, 1));
        // The branch that does not exist yet has the same target as HEAD. With the first commit it becomes a normal branch.
        key ??= style == UnbornStyle ? new RefSelection(_content.State.Head.Branch!) : target is not null ? target : _owner is { } owner ? (owner, _ownerTextCount++) : null;
        Labels.Add(new Label(key, _owner, text, position, bounds, style, target, target is not null && target == _content.Selection));
    }

    private void AddCommitEdge(CommitEdge edge)
    {
        var brush = edge.Child.IsUnreachable ? Palette.Unreachable : Palette.Lanes[(edge.ParentIndex == 0 ? edge.Child.Lane : edge.Lane) % Palette.Lanes.Length];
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
            Lines.Add(CreateLine(key, [from, from, to, to], new Pen(brush, 2, DottedStyle), style, null, direction));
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

    private double GetColumnX(int column) => _objectsLeft + column * (_objectWidth + NameWidth);

    private double GetObjectY(double row) => _isHorizontal ? _objectsTop + row * RowHeight : GetY(row);

    private void AddObjects(ObjectLayout layout)
    {
        if (layout.Nodes.IsEmpty && layout.DanglingPosition is null) return;
        if (_isHorizontal) PlaceObjectsBelow(layout);
        foreach (var edge in layout.Edges.Where(edge => edge.Commit is null)) AddObjectEdge(edge);
        var routeIndex = 0;
        foreach (var commit in layout.Edges.Where(edge => edge.Commit is not null))
        {
            AddHistoryEdge(commit.Commit!, commit.Target, commit.Y, routeIndex++, 0);
            var position = 1;
            foreach (var tag in layout.Tags.Where(tag => tag.Commit == commit.Commit)) AddHistoryEdge(tag.Commit, tag.Tag, tag.Tag.Y, routeIndex++, position++);
        }
        foreach (var node in layout.Nodes) AddBox(node);
        if (layout.DanglingPosition is { } heading)
        {
            var text = layout.HiddenDangling == 0 ? "Unreachable objects" : $"Unreachable objects ({ObjectLayout.MaxDangling} of {ObjectLayout.MaxDangling + layout.HiddenDangling})";
            AddText(text, Palette.Text, _objectsLeft, GetObjectY(heading));
        }
    }

    /// <summary>The objects begin below their commit, unless there is more room on the left.</summary>
    private void PlaceObjectsBelow(ObjectLayout layout)
    {
        var lines = Math.Min(layout.Edges.Count(edge => edge.Commit is not null) + layout.Tags.Length, MaxRoutes);
        var width = layout.Nodes.Select(node => node.Column).DefaultIfEmpty(0).Max() * (_objectWidth + NameWidth) + _objectWidth;
        var commits = layout.Edges.Select(edge => edge.Commit).OfType<CommitNode>().Select(commit => FindCommit(commit.Commit.Id)!.Value.X);
        var left = Math.Min(commits.DefaultIfEmpty(TotalWidth).Min() - 20, TotalWidth - width - 20);
        _objectsLeft = Math.Max(left, 26 + lines * RouteDistance);
        _objectsTop += 44 + lines * RouteDistance;
    }

    private void AddBox(ObjectNode node)
    {
        var (name, fill, radius) = node.Kind switch
        {
            ObjectNodeKind.Index => ("Index", Palette.IndexFill, 0.0),
            ObjectNodeKind.Summary => (node.Text!, Palette.Background, 12.0),
            ObjectNodeKind.Tree => ($"tree {node.Id!.Value.ToShortString()}", Palette.TreeFill, 0.0),
            ObjectNodeKind.Blob => ($"blob {node.Id!.Value.ToShortString()}", Palette.Background, 12.0),
            ObjectNodeKind.Tag => ($"tag {node.Id!.Value.ToShortString()}", Palette.TagFill, 6.0),
            _ => ($"commit {node.Id!.Value.ToShortString()}", Palette.OtherFill, 4.0)
        };
        if (node.CanToggle) name = (node.IsExpanded ? "− " : "+ ") + name;
        var pen = node.IsDangling ? DashedPen : ObjectPen;
        var use = "";
        // The word is necessary because nobody should have to rely on the color.
        if (node.Use == ObjectUse.Both) use = "both";
        else if (node.Use == ObjectUse.OnlyNewer) (use, fill, pen) = ("new", Palette.BranchFill, NewObjectPen);
        else if (node.Use == ObjectUse.OnlyOlder) (use, fill, pen) = ("old", Palette.NoticeFill, OldObjectPen);
        var isSelected = _content.Selection is ObjectViewSelection selection && selection.Matches(node);
        if (isSelected) pen = node.IsDangling ? UnreachableSelectionPen : SelectionPen;

        var y = GetObjectY(node.Y);
        var text = _texts.Get(name, node.IsDangling ? Palette.PaleText : Palette.Text, isHash: node.Id is not null);
        var width = Math.Max(_objectWidth, node.Kind == ObjectNodeKind.Summary ? text.Width + 20 : 0);
        var bounds = new Rect(GetColumnX(node.Column), y - ObjectHeight / 2, width, ObjectHeight);
        Boxes.Add(new Box(bounds, fill, pen, radius, node));
        AddShape(text, new Point(bounds.Left + 10, y - text.Height / 2), null, null, GetKey(node));
        if (use.Length == 0) return;
        var useText = _texts.Get(use, Palette.Text);
        AddShape(useText, new Point(bounds.Right - 8 - useText.Width, y - useText.Height / 2), null, null, (GetKey(node), "use"));
    }

    /// <summary>Identifies an object in different scenes.</summary>
    public static object GetKey(ObjectNode node) => (node.Kind, node.Id, node.Text);

    /// <summary>Connects a commit with its root tree or an annotated tag with its commit.</summary>
    /// <param name="index">In the horizontal arrangement all lines run side by side, so every one needs its own place.</param>
    private void AddHistoryEdge(CommitNode commit, ObjectNode node, double row, int index, int position)
    {
        var isTag = node.Kind == ObjectNodeKind.Tag;
        var y = GetObjectY(row);
        var target = new Point(GetColumnX(node.Column), GetObjectY(node.Y));
        if (!_isHorizontal)
        {
            // From the end of the commit text to the root tree.
            var left = _objectsLeft - 60;
            var end = Labels.Where(label => label.Commit == commit.Commit.Id).Select(label => label.Bounds.Right + 14).DefaultIfEmpty(left).Max();
            if (!isTag) AddCurve(new Point(Math.Min(end, left), y), new Point(left + 20, y), target, new Vector(1, 0));
            else AddCurve(target, new Point(left + 30, target.Y), new Point(Math.Min(end, left), FindCommit(commit.Commit.Id)!.Value.Y + 7), new Vector(-1, 0));
            return;
        }
        var start = FindCommit(commit.Commit.Id)!.Value + new Vector(position * 9, LaneTextHeight - 4);
        var offset = Math.Min(index, MaxRoutes) * RouteDistance;
        var (channel, side) = (_objectsTop - 26 - offset, _objectsLeft - 18 - offset);
        Point[] corners = [start, new(start.X, channel), new(side, channel), new(side, y), new(GetColumnX(0), y), target];
        if (isTag) Array.Reverse(corners);
        Point[] points = [corners[0], .. corners.Skip(1).Zip(corners, (end, begin) => new[] { begin, end, end }).SelectMany(part => part)];
        Lines.Add(CreateLine(null, points, ObjectPen, ObjectPen, ObjectPen.Brush, isTag ? new Vector(0, -1) : new Vector(1, 0)));
    }

    private void AddObjectEdge(ObjectEdge edge)
    {
        var target = new Point(GetColumnX(edge.Target.Column), GetObjectY(edge.Target.Y));
        var y = GetObjectY(edge.Y);
        var source = new Point(GetColumnX(edge.Source!.Column) + _objectWidth, GetObjectY(edge.Source.Y));
        // The line passes its own free row up to the column of the target and only then turns to it.
        var nameEnd = new Point(Math.Max(source.X + NameWidth, target.X) - 34, y);
        AddCurve(source, new Point(source.X + 34, y), nameEnd, null);
        AddCurve(nameEnd, nameEnd, target, new Vector(1, 0));
        AddShape(_texts.Get(ShortenPath(edge.Name, 18), Palette.Text), new Point(source.X + 36, y - 17), null, null);
    }

    /// <summary>The name of the file is more important than the folders.</summary>
    private static string ShortenPath(string path, int length) =>
        path.Length > length && path.Contains('/') ? "…" + path[^(length - 1)..] : Shorten(path, length);

    /// <param name="direction">Null for a line without an arrow.</param>
    private void AddCurve(Point start, Point corner, Point end, Vector? direction)
    {
        var (before, after) = ((start.X + corner.X) / 2, (corner.X + end.X) / 2);
        Point[] points =
        [
            start, new Point(before, start.Y), new Point(before, corner.Y), corner, new Point(after, corner.Y), new Point(after, end.Y), end
        ];
        Lines.Add(CreateLine(null, points, ObjectPen, ObjectPen, direction is null ? null : ObjectPen.Brush, direction ?? new Vector(1, 0)));
    }
}
