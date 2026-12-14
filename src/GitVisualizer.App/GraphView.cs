using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Draws commits, refs and objects. It is a single control because one control per commit would be too slow.</summary>
public sealed class GraphView : Control
{
    private const double MinScale = 0.05;
    private const double MaxScale = 4;

    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.Parse("#DDEBFF"));
    private static readonly IPen SelectedLabelPen = new Pen(new SolidColorBrush(Color.Parse("#0550AE")), 3);

    private readonly TextCache _texts = new();
    private GraphContent? _content;
    private GraphScene? _scene;
    private double _scale = 1;
    private Vector _offset;
    private Point? _dragStart;
    private bool _dragged;

    public GraphView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>Raised with null if the user clicks beside all elements.</summary>
    public event Action<Selection?>? Selected;

    public event Action<ObjectId>? SectionClicked;
    public event Action<ObjectId>? TreeClicked;

    /// <summary>Raised if the user opens the context menu of an element.</summary>
    public event Action<Selection>? MenuRequested;

    private bool IsHorizontal => _content?.View.IsHorizontal == true;

    /// <summary>Replaces the content. The visible part does not jump.</summary>
    public void Show(GraphContent? content)
    {
        var isFirst = _content is null;
        var wasAtStart = IsAtStart();
        var turned = content is not null && _content is not null && content.View.IsHorizontal != IsHorizontal;
        var anchor = isFirst || turned || content is null ? null : FindAnchor(content, wasAtStart);
        var before = anchor is { } id ? _scene!.FindCommit(id) : null;

        _content = content;
        _scene = content is null ? null : new GraphScene(content, _texts);
        if (before is { } old && _scene!.FindCommit(anchor!.Value) is { } now) _offset += (old - now) * _scale;
        else if (isFirst || turned || content is null) ResetView();
        else if (wasAtStart) MoveToStart();
        if (turned && content!.SelectedCommit is { } selected) BringIntoView(selected);
        InvalidateVisual();
    }

    /// <summary>Finds a commit that keeps its position on the screen.</summary>
    private ObjectId? FindAnchor(GraphContent next, bool isAtStart)
    {
        if (ReferenceEquals(next.History, _content!.History) && next.SelectedCommit is { } selected && IsOnScreen(selected)) return selected;
        // New commits have to become visible, so the view does not follow the old ones.
        if (isAtStart && !ReferenceEquals(next.History, _content.History)) return null;
        return _content.History.Nodes.Select(node => (ObjectId?)node.Commit.Id).FirstOrDefault(id => IsOnScreen(id!.Value));

        bool IsOnScreen(ObjectId id)
        {
            if (!next.History.ById.ContainsKey(id) || _scene!.FindCommit(id) is not { } position) return false;
            var screen = ToScreen(position);
            return IsHorizontal ? screen.X >= 0 && screen.X <= Bounds.Width : screen.Y >= 0 && screen.Y <= Bounds.Height;
        }
    }

    /// <summary>The newest commits are at the start, in the horizontal arrangement on the right.</summary>
    private double GetStartX(double width) => Math.Min(0, width - (_scene?.Extent.Width ?? 0) * _scale);

    private bool IsAtStart() => IsHorizontal ? _offset.X <= GetStartX(Bounds.Width) + 1 : _offset.Y >= -1;

    private void MoveToStart() => _offset = IsHorizontal ? new Vector(GetStartX(Bounds.Width), _offset.Y) : new Vector(_offset.X, 0);

    public void ResetView()
    {
        _scale = 1;
        _offset = default;
        MoveToStart();
        InvalidateVisual();
    }

    public void FitToWindow()
    {
        if (_scene is not { Extent: { Width: > 0, Height: > 0 } extent } || Bounds.Width <= 0) return;
        _scale = Math.Clamp(Math.Min(Bounds.Width / extent.Width, Bounds.Height / extent.Height), MinScale, 1);
        _offset = default;
        MoveToStart();
        InvalidateVisual();
    }

    /// <summary>Moves the view only if the commit is not clearly visible.</summary>
    public void BringIntoView(ObjectId id)
    {
        if (_scene?.FindCommit(id) is not { } position) return;
        var screen = ToScreen(position);
        var area = new Rect(Bounds.Size).Deflate(new Thickness(Math.Min(60, Bounds.Width / 4), Math.Min(40, Bounds.Height / 4)));
        if (!area.Contains(IsHorizontal ? screen : screen.WithX(area.X))) Center(position);
    }

    /// <summary>Returns false if the commit is not displayed.</summary>
    public bool Center(ObjectId id)
    {
        if (_scene?.FindCommit(id) is not { } position) return false;
        Center(position);
        return true;
    }

    private void Center(Point position)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2) - position * _scale;
        // In the vertical arrangement the texts are on the right of the commits and should stay visible.
        _offset = new Vector(IsHorizontal ? center.X : Math.Min(0, center.X), center.Y);
        Pan(default);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        if (IsHorizontal && _offset.X <= GetStartX(e.PreviousSize.Width) + 1) MoveToStart();
        base.OnSizeChanged(e);
    }

    private Point ToScreen(Point point) => point * _scale + _offset;
    private Rect ToScreen(Rect bounds) => new(ToScreen(bounds.TopLeft), ToScreen(bounds.BottomRight));
    private Point ToContent(Point point) => (point - _offset) / _scale;

    internal GraphContent? Content => _content;

    internal bool HasObject(Func<ObjectNode, bool> condition) => _scene?.Boxes.Any(box => condition(box.Node)) == true;

    /// <summary>Position of an object in this control.</summary>
    internal Rect FindObject(Func<ObjectNode, bool> condition) => ToScreen(_scene!.Boxes.First(box => condition(box.Node)).Bounds);

    /// <summary>Position of a commit in this control.</summary>
    internal Point? FindCommit(ObjectId id) => _scene?.FindCommit(id) is { } position ? ToScreen(position) : null;

    /// <summary>Position of the label of a ref in this control.</summary>
    internal Rect? FindLabel(Selection target) =>
        _scene?.Labels.FirstOrDefault(label => label.Target == target) is { } found ? ToScreen(found.Bounds) : null;

    public override void Render(DrawingContext context)
    {
        // The whole area has to be painted to receive pointer events.
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        if (_content is null || _scene is null) return;
        var visible = new Rect(ToContent(default), ToContent(new Point(Bounds.Width, Bounds.Height))).Inflate(GraphScene.RowHeight);

        using var transform = context.PushTransform(Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset));
        if (_content.SelectedCommit is { } selected && _scene.FindCommit(selected) is { } position)
            context.DrawRectangle(SelectionBrush, null, new RoundedRect(_scene.GetCell(position), 6));
        foreach (var line in _scene.Lines)
        {
            if (!IsVisible(line.Bounds)) continue;
            context.DrawGeometry(null, line.Pen, line.Geometry);
            if (line.Arrow is not null) context.DrawGeometry(line.ArrowBrush, null, line.Arrow);
        }
        foreach (var node in _scene.Nodes)
            if (visible.Contains(node.Center)) DrawNode(context, node);
        foreach (var box in _scene.Boxes)
            if (IsVisible(box.Bounds)) context.DrawRectangle(box.Fill, box.Pen, new RoundedRect(box.Bounds, box.Radius));
        // Text is unreadable and slow if it is very small.
        if (_scale * TextCache.FontSize < 3) return;
        foreach (var label in _scene.Labels)
        {
            if (!IsVisible(label.Bounds)) continue;
            if (label.Style is { } style)
                context.DrawRectangle(style.Fill, label.IsSelected ? SelectedLabelPen : style.Border, new RoundedRect(label.Bounds, style.Radius));
            context.DrawText(label.Text, label.Position);
        }

        // Straight lines have no extent in one direction, so they would not count as an intersection.
        bool IsVisible(Rect bounds) =>
            bounds.Left <= visible.Right && bounds.Right >= visible.Left && bounds.Top <= visible.Bottom && bounds.Bottom >= visible.Top;
    }

    private static void DrawNode(DrawingContext context, GraphScene.Node node)
    {
        const double radius = GraphScene.CommitRadius;
        var square = new Rect(node.Center, default(Size)).Inflate(radius);
        if (node.Halo is not null) context.DrawEllipse(node.Halo, null, node.Center, radius + 4, radius + 4);
        switch (node.Commit.Kind)
        {
            case CommitNodeKind.Stash:
                context.DrawRectangle(node.Fill, node.Pen, square);
                break;
            case CommitNodeKind.Section:
                context.DrawRectangle(Brushes.White, new Pen(GraphScene.TextBrush, 1.2), new RoundedRect(square, radius));
                foreach (var offset in new[] { -3.5, 0, 3.5 })
                    context.DrawEllipse(GraphScene.TextBrush, null, node.Center + new Vector(0, offset), 1.2, 1.2);
                break;
            default:
                context.DrawEllipse(node.Fill, node.Pen, node.Center, radius, radius);
                break;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) Zoom(Math.Pow(1.2, e.Delta.Y), e.GetPosition(this));
        // The wheel moves along the history.
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) != IsHorizontal && e.Delta.X == 0) Pan(new Vector(e.Delta.Y, 0) * 60);
        else Pan(e.Delta * 60);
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
        var size = (_scene?.Extent ?? default) * _scale;
        _offset = new Vector(
            Math.Clamp(_offset.X + distance.X, Math.Min(0, 100 - size.Width), Math.Max(0, Bounds.Width - 100)),
            Math.Clamp(_offset.Y + distance.Y, Math.Min(0, 100 - size.Height), Math.Max(0, Bounds.Height - 100)));
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsRightButtonPressed && _dragStart is null)
        {
            if (FindElement(ToContent(e.GetPosition(this))) is { } element) MenuRequested?.Invoke(element);
            return;
        }
        if (!properties.IsLeftButtonPressed) return;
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
        if (_dragStart is null || e.InitialPressMouseButton != MouseButton.Left) return;
        _dragStart = null;
        e.Pointer.Capture(null);
        if (!_dragged) Click(ToContent(e.GetPosition(this)));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragStart = null;
    }

    private void Click(Point position)
    {
        if (_scene is null) return;
        if (_scene.Boxes.FirstOrDefault(box => box.Bounds.Contains(position)) is { } box)
        {
            if (box.Node is { Kind: ObjectNodeKind.Tree, IsDangling: false, Column: > 0 }) TreeClicked?.Invoke(box.Node.Id!.Value);
            return;
        }
        if (FindNode(position) is { Kind: CommitNodeKind.Section } section) SectionClicked?.Invoke(section.Commit.Id);
        else Selected?.Invoke(FindElement(position));
    }

    private Selection? FindElement(Point position)
    {
        if (_scene is null) return null;
        if (_scene.Labels.FirstOrDefault(label => label.Target is not null && label.Bounds.Contains(position)) is { } found) return found.Target;
        return FindNode(position) is { Kind: not CommitNodeKind.Section } node ? new CommitSelection(node.Commit.Id) : null;
    }

    private CommitNode? FindNode(Point position) =>
        _scene!.Nodes.FirstOrDefault(node => _scene.GetCell(node.Center).Contains(position))?.Commit;
}
