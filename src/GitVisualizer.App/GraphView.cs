using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Draws commits, refs and objects. It is a single control because one control per commit would be too slow.</summary>
public sealed class GraphView : Control
{
    private const double RowHeight = 34;
    private const double LaneWidth = 24;
    private const double LeftMargin = 24;
    private const double TopMargin = 28;
    private const double CommitRadius = 7;
    private const double FontSize = 13;
    private const int MaxSubjectLength = 60;
    private const double ObjectWidth = 130;
    private const double ObjectHeight = 24;
    private const double NameWidth = 170;
    private const double MinScale = 0.05;
    private const double MaxScale = 4;

    private static readonly Typeface Font = new("Inter, Segoe UI, sans-serif");
    private static readonly Typeface HashFont = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    private static readonly IBrush TextBrush = Brush("#1F2328");
    private static readonly IBrush PaleTextBrush = Brush("#656D76");
    private static readonly IBrush SelectionBrush = Brush("#DDEBFF");
    private static readonly IPen SelectionPen = new Pen(Brush("#0550AE"), 2.5);
    private static readonly IPen ObjectPen = new Pen(Brush("#57606A"), 1.2);
    private static readonly IPen DanglingPen = new Pen(Brush("#656D76"), 1.2, DashStyle.Dash);
    private static readonly IBrush UnreachableBrush = Brush("#AFB8C1");

    /// <summary>Okabe-Ito palette, which can be distinguished with common color vision deficiencies.</summary>
    private static readonly IBrush[] LaneBrushes =
        [Brush("#0072B2"), Brush("#D55E00"), Brush("#009E73"), Brush("#CC79A7"), Brush("#B8860B"), Brush("#3A9BD1"), Brush("#555555")];

    private sealed record Line(Geometry Geometry, IPen Pen, IBrush? ArrowBrush, Geometry? Arrow, double Top, double Bottom);
    private sealed record Label(FormattedText Text, Point Position, IBrush? Fill = null, IPen? Border = null, double Radius = 3);
    private sealed record Circle(Point Center, IBrush Fill, IPen Pen, ObjectId Commit);
    private sealed record Box(Rect Bounds, IBrush Fill, IPen Pen, double Radius, ObjectNode Node);

    private readonly List<Line> _lines = [];
    private readonly List<Label> _labels = [];
    private readonly List<Circle> _circles = [];
    private readonly List<Box> _boxes = [];
    private readonly Dictionary<(string, IBrush, bool), FormattedText> _texts = [];
    private GraphContent? _content;
    private double _objectsLeft;
    private Size _extent;
    private double _scale = 1;
    private Vector _offset;
    private Point? _dragStart;
    private bool _dragged;

    public GraphView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public event Action<ObjectId?>? CommitClicked;
    public event Action<ObjectId>? TreeClicked;

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    /// <summary>Replaces the content. The visible part does not jump.</summary>
    public void Show(GraphContent? content)
    {
        var anchor = content is null || _content is null ? null : FindAnchor(content);
        var before = anchor is { } id ? GetCommitPosition(_content!, id) : default;
        _content = content;
        Build();
        if (anchor is { } same) _offset += (before - GetCommitPosition(content!, same)) * _scale;
        if (content is null) ResetView();
        InvalidateVisual();
    }

    /// <summary>Finds a commit that keeps its position on the screen.</summary>
    private ObjectId? FindAnchor(GraphContent next)
    {
        bool IsVisible(ObjectId id) => next.History.ById.ContainsKey(id) && _content!.History.ById.ContainsKey(id)
            && new Rect(Bounds.Size).Inflate(1).Contains(ToScreen(GetCommitPosition(_content, id)).WithX(0));

        if (ReferenceEquals(next.History, _content!.History) && next.SelectedCommit is { } selected && IsVisible(selected)) return selected;
        // At the upper end new commits have to become visible, so the view does not follow the old ones.
        if (_offset.Y >= -1 && !ReferenceEquals(next.History, _content.History)) return null;
        return _content.History.Nodes.Select(node => (ObjectId?)node.Commit.Id).FirstOrDefault(id => IsVisible(id!.Value));
    }

    public void ResetView()
    {
        _scale = 1;
        _offset = default;
        InvalidateVisual();
    }

    public void FitToWindow()
    {
        if (_extent.Width <= 0 || Bounds.Width <= 0) return;
        _scale = Math.Clamp(Math.Min(Bounds.Width / _extent.Width, Bounds.Height / _extent.Height), MinScale, 1);
        _offset = default;
        InvalidateVisual();
    }

    private static Point GetCommitPosition(GraphContent content, ObjectId id)
    {
        var node = content.History.ById[id];
        return new Point(GetLaneX(node.Lane), GetY(content.Objects.CommitPositions[node.Row]));
    }

    private static double GetLaneX(int lane) => LeftMargin + lane * LaneWidth;
    private static double GetY(double row) => TopMargin + row * RowHeight;
    private Point ToScreen(Point point) => point * _scale + _offset;
    private Point ToContent(Point point) => (point - _offset) / _scale;

    private FormattedText GetText(string text, IBrush brush, bool isHash = false)
    {
        if (_texts.Count > 20_000) _texts.Clear();
        if (!_texts.TryGetValue((text, brush, isHash), out var result))
        {
            // Control characters from the repository must not influence the layout.
            var safe = string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c));
            _texts[(text, brush, isHash)] = result =
                new FormattedText(safe, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, isHash ? HashFont : Font, FontSize, brush);
        }
        return result;
    }

    private void Build()
    {
        _lines.Clear();
        _labels.Clear();
        _circles.Clear();
        _boxes.Clear();
        _extent = default;
        if (_content is not { } content) return;
        var y = content.Objects.CommitPositions;

        foreach (var edge in content.History.Edges) AddCommitEdge(edge, y);
        var refs = content.State.Refs.Where(r => r.Peeled is not null).ToLookup(r => r.Peeled!.Value);
        var textLeft = GetLaneX(content.History.LaneCount) + 4;
        _objectsLeft = textLeft;
        foreach (var node in content.History.Nodes) AddCommit(node, GetY(y[node.Row]), textLeft, refs[node.Commit.Id]);
        _objectsLeft += 70;
        AddObjects(content.Objects);
        _extent = new Size(
            _boxes.Select(box => box.Bounds.Right).Append(_objectsLeft).Max() + 20,
            GetY(content.Objects.Height));
    }

    private void AddCommit(CommitNode node, double y, double left, IEnumerable<Ref> refs)
    {
        var commit = node.Commit;
        var brush = node.IsUnreachable ? UnreachableBrush : LaneBrushes[node.Lane % LaneBrushes.Length];
        _circles.Add(new Circle(new Point(GetLaneX(node.Lane), y), node.IsUnreachable ? Brushes.White : brush,
            node.IsUnreachable ? DanglingPen : new Pen(Brushes.White, 1.5), commit.Id));

        var textBrush = node.IsUnreachable ? PaleTextBrush : TextBrush;
        var x = AddLabel(commit.Id.ToShortString(), PaleTextBrush, left, y, isHash: true) + 10;
        var subject = commit.Subject.Length > MaxSubjectLength ? commit.Subject[..MaxSubjectLength] + "…" : commit.Subject;
        x = AddLabel(subject.Length == 0 ? "(no message)" : subject, textBrush, x, y) + 12;

        var head = _content!.State.Head;
        if (head.IsDetached && head.Target == commit.Id) x = AddHead(x, y);
        foreach (var r in refs)
        {
            if (r.Name == head.Branch) x = AddLabel("→", TextBrush, AddHead(x, y) - 6, y) + 2;
            x = AddRef(r.Name, x, y);
        }
        _objectsLeft = Math.Max(_objectsLeft, x);
    }

    private double AddHead(double x, double y) =>
        AddLabel("HEAD", Brushes.White, x + 5, y, fill: TextBrush, border: null, radius: 9) + 13;

    private double AddRef(string name, double x, double y)
    {
        // The kinds differ in shape and border, not only in color.
        var (prefix, fill, border, radius) = name switch
        {
            _ when name.StartsWith("refs/heads/", StringComparison.Ordinal) => ("refs/heads/", "#D4EDDA", new Pen(Brush("#1A7F37"), 1.5), 3.0),
            _ when name.StartsWith("refs/remotes/", StringComparison.Ordinal) => ("refs/remotes/", "#FFFFFF", new Pen(Brush("#0550AE"), 1.5, DashStyle.Dash), 3.0),
            _ when name.StartsWith("refs/tags/", StringComparison.Ordinal) => ("refs/tags/", "#FFF3C4", new Pen(Brush("#7D4E00"), 1.0), 9.0),
            _ => ("refs/", "#EAEEF2", new Pen(Brush("#57606A"), 1.0), 0.0)
        };
        return AddLabel(name[prefix.Length..], TextBrush, x + 5, y, fill: Brush(fill), border: border, radius: radius) + 13;
    }

    /// <returns>The right end of the text.</returns>
    private double AddLabel(string text, IBrush brush, double x, double y, bool isHash = false, IBrush? fill = null, IPen? border = null, double radius = 3)
    {
        var formatted = GetText(text, brush, isHash);
        _labels.Add(new Label(formatted, new Point(x, y - formatted.Height / 2), fill, border, radius));
        return x + formatted.Width;
    }

    private void AddCommitEdge(CommitEdge edge, IReadOnlyList<double> positions)
    {
        var brush = edge.Child.IsUnreachable ? UnreachableBrush : LaneBrushes[(edge.ParentIndex == 0 ? edge.Child.Lane : edge.Lane) % LaneBrushes.Length];
        // The line to the first parent is thicker than the lines to the other parents.
        var pen = new Pen(brush, edge.ParentIndex == 0 ? 2.5 : 1.3, edge.Child.IsUnreachable ? DashStyle.Dash : null);
        var start = new Point(GetLaneX(edge.Child.Lane), GetY(positions[edge.Child.Row]));
        if (edge.Parent is not { } parent)
        {
            // A short dotted line shows that the history continues although the parent is not displayed.
            var stub = start + new Vector(0, RowHeight * 0.75);
            _lines.Add(new Line(new LineGeometry(start, stub), new Pen(brush, 2, DashStyle.Dot), null, null, start.Y, stub.Y));
            return;
        }

        var end = new Point(GetLaneX(parent.Lane), GetY(positions[parent.Row]));
        var laneX = GetLaneX(edge.Lane);
        var geometry = new StreamGeometry();
        Point beforeEnd;
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, false);
            if (parent.Row == edge.Child.Row + 1)
            {
                var middle = (start.Y + end.Y) / 2;
                beforeEnd = end.X == start.X ? start : new Point(end.X, middle);
                context.CubicBezierTo(new Point(start.X, middle), new Point(end.X, middle), end);
            }
            else
            {
                var upper = new Point(laneX, start.Y + RowHeight);
                var lower = new Point(laneX, end.Y - RowHeight);
                context.CubicBezierTo(new Point(start.X, start.Y + RowHeight / 2), new Point(laneX, start.Y + RowHeight / 2), upper);
                context.LineTo(lower);
                beforeEnd = new Point(end.X, end.Y - RowHeight / 2);
                context.CubicBezierTo(new Point(laneX, end.Y - RowHeight / 2), beforeEnd, end);
            }
            context.EndFigure(false);
        }
        _lines.Add(new Line(geometry, pen, brush, CreateArrow(end - new Vector(0, CommitRadius + 1), new Vector(0, 1)), start.Y, end.Y));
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
            _boxes.Add(new Box(bounds, Brush(fill), node.IsDangling ? DanglingPen : ObjectPen, radius, node));
            AddLabel(name, node.IsDangling ? PaleTextBrush : TextBrush, bounds.Left + 10, GetY(node.Y), isHash: node.Kind != ObjectNodeKind.Index);
        }
        if (layout.DanglingPosition is { } position) AddLabel("Unreachable objects", TextBrush, _objectsLeft, GetY(position));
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
        var name = edge.Name.Length > 18 ? edge.Name[..17] + "…" : edge.Name;
        _labels.Add(new Label(GetText(name, TextBrush), new Point(source.X + 36, y - 17)));

        void AddCurve(Point start, Point corner, Point end, bool withArrow = true)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(start, false);
                if (corner != start) context.CubicBezierTo(new Point((start.X + corner.X) / 2, start.Y), new Point((start.X + corner.X) / 2, corner.Y), corner);
                var middle = (corner.X + end.X) / 2;
                context.CubicBezierTo(new Point(middle, corner.Y), new Point(middle, end.Y), end);
                context.EndFigure(false);
            }
            _lines.Add(new Line(geometry, ObjectPen, withArrow ? brush : null, withArrow ? CreateArrow(end, new Vector(1, 0)) : null,
                Math.Min(Math.Min(start.Y, corner.Y), end.Y), Math.Max(Math.Max(start.Y, corner.Y), end.Y)));
        }
    }

    internal bool HasObject(Func<ObjectNode, bool> condition) => _boxes.Any(box => condition(box.Node));

    /// <summary>Position of an object in this control.</summary>
    internal Rect FindObject(Func<ObjectNode, bool> condition)
    {
        var bounds = _boxes.First(box => condition(box.Node)).Bounds;
        return new Rect(ToScreen(bounds.TopLeft), ToScreen(bounds.BottomRight));
    }

    public override void Render(DrawingContext context)
    {
        // The whole area has to be painted to receive pointer events.
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        if (_content is null) return;
        var top = ToContent(default).Y - RowHeight;
        var bottom = ToContent(new Point(0, Bounds.Height)).Y + RowHeight;

        using var transform = context.PushTransform(Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset));
        if (_content.SelectedCommit is { } selected && _content.History.ById.ContainsKey(selected))
        {
            var y = GetCommitPosition(_content, selected).Y;
            context.DrawRectangle(SelectionBrush, null, new RoundedRect(new Rect(6, y - 15, _objectsLeft - 70, 30), 6));
        }
        foreach (var line in _lines)
        {
            if (line.Bottom < top || line.Top > bottom) continue;
            context.DrawGeometry(null, line.Pen, line.Geometry);
            if (line.Arrow is not null) context.DrawGeometry(line.ArrowBrush, null, line.Arrow);
        }
        foreach (var circle in _circles)
        {
            if (circle.Center.Y < top || circle.Center.Y > bottom) continue;
            var pen = circle.Commit == _content.SelectedCommit ? SelectionPen : circle.Pen;
            context.DrawEllipse(circle.Fill, pen, circle.Center, CommitRadius, CommitRadius);
        }
        foreach (var box in _boxes)
            if (box.Bounds.Bottom >= top && box.Bounds.Top <= bottom)
                context.DrawRectangle(box.Fill, box.Pen, new RoundedRect(box.Bounds, box.Radius));
        // Text is unreadable and slow if it is very small.
        if (_scale * FontSize < 3) return;
        foreach (var label in _labels)
        {
            if (label.Position.Y > bottom || label.Position.Y + label.Text.Height < top) continue;
            if (label.Fill is not null || label.Border is not null)
            {
                var bounds = new Rect(label.Position, new Size(label.Text.Width, label.Text.Height)).Inflate(new Thickness(5, 1));
                context.DrawRectangle(label.Fill, label.Border, new RoundedRect(bounds, label.Radius));
            }
            context.DrawText(label.Text, label.Position);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) Zoom(Math.Pow(1.2, e.Delta.Y), e.GetPosition(this));
        else Pan(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? new Vector(e.Delta.Y, 0) * 60 : e.Delta * 60);
        e.Handled = true;
    }

    /// <summary>Changes the scale, the given position on the screen stays where it is.</summary>
    public void Zoom(double factor, Point center)
    {
        var fixedPoint = ToContent(center);
        _scale = Math.Clamp(_scale * factor, MinScale, MaxScale);
        _offset = center - fixedPoint * _scale;
        InvalidateVisual();
    }

    public void Pan(Vector distance)
    {
        // A part of the graph always remains visible.
        var size = _extent * _scale;
        _offset = new Vector(
            Math.Clamp(_offset.X + distance.X, Math.Min(0, 100 - size.Width), Math.Max(0, Bounds.Width - 100)),
            Math.Clamp(_offset.Y + distance.Y, Math.Min(0, 100 - size.Height), Math.Max(0, Bounds.Height - 100)));
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        _dragStart = e.GetPosition(this);
        _dragged = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragStart is not { } start) return;
        var position = e.GetPosition(this);
        if (!_dragged && Math.Abs(position.X - start.X) + Math.Abs(position.Y - start.Y) < 4) return;
        _dragged = true;
        Pan(position - start);
        _dragStart = position;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragStart is null) return;
        _dragStart = null;
        e.Pointer.Capture(null);
        if (!_dragged) Click(ToContent(e.GetPosition(this)));
    }

    private void Click(Point position)
    {
        if (_boxes.FirstOrDefault(box => box.Bounds.Contains(position)) is { } box)
        {
            if (box.Node is { Kind: ObjectNodeKind.Tree, IsDangling: false, Column: > 0 }) TreeClicked?.Invoke(box.Node.Id!.Value);
            return;
        }
        var commit = position.X < _objectsLeft - 60
            ? _circles.Where(circle => Math.Abs(circle.Center.Y - position.Y) <= RowHeight / 2).Select(circle => (ObjectId?)circle.Commit).FirstOrDefault()
            : null;
        CommitClicked?.Invoke(commit);
    }
}
