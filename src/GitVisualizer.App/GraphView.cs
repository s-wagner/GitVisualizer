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

    private readonly TextCache _texts = new();
    private GraphContent? _content;
    private GraphScene? _scene;
    private double _scale = 1;
    private Vector _offset;
    private Point? _dragStart;
    private bool _dragged;
    private GraphTransition? _transition;
    private bool _isFrameRequested;
    private RepositoryEvent? _highlight;
    private HashSet<ObjectId> _highlightedCommits = [];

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

    /// <summary>Replaced by tests.</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>Replaced by tests.</summary>
    internal Func<bool> PrefersReducedMotion { get; set; } = SystemOptions.PrefersReducedMotion;

    internal bool IsInTransition => _transition is { IsFinished: false };

    /// <summary>Emphasizes the commits and refs of an event as long as they exist, null to end this.</summary>
    public void Highlight(RepositoryEvent? item)
    {
        _highlight = item;
        _highlightedCommits = [.. item?.Commits ?? []];
        InvalidateVisual();
        if (item is null || _scene is null) return;
        // The target of a ref is the first commit of the event.
        foreach (var id in item.Commits)
        {
            if (_scene.FindCommit(id) is null) continue;
            BringIntoView(id);
            return;
        }
        if (_scene.Labels.FirstOrDefault(IsHighlighted) is { Commit: { } commit }) BringIntoView(commit);
    }

    /// <summary>Number of commits and refs that are emphasized.</summary>
    internal int HighlightCount => _highlight is null || _scene is null ? 0 : _scene.Nodes.Count(IsHighlighted) + _scene.Labels.Count(IsHighlighted);

    private bool IsHighlighted(GraphScene.Node node) =>
        node.Commit.Kind == CommitNodeKind.Section ? node.Commit.Section.Any(commit => _highlightedCommits.Contains(commit.Id)) : _highlightedCommits.Contains(node.Commit.Commit.Id);

    private bool IsHighlighted(GraphScene.Label label) => label.Target switch
    {
        RefSelection { Name: var name } => _highlight!.Refs.Contains(name),
        HeadSelection { Worktree: null } => _highlight!.Refs.Contains("HEAD"),
        _ => false
    };

    private bool IsHorizontal => _content?.View.IsHorizontal == true;

    /// <summary>Replaces the content. The visible part does not jump.</summary>
    public void Show(GraphContent? content)
    {
        var isFirst = _content is null;
        var wasAtStart = IsAtStart();
        var turned = content is not null && _content is not null && content.View.IsHorizontal != IsHorizontal;
        var anchor = isFirst || turned || content is null ? null : FindAnchor(content, wasAtStart);
        var before = anchor is { } id ? _scene!.FindCommit(id) : null;
        var (oldContent, oldScene, oldOffset) = (_content, _scene, _offset);

        _content = content;
        _scene = content is null ? null : new GraphScene(content, _texts);
        if (before is { } old && _scene!.FindCommit(anchor!.Value) is { } now) _offset += (old - now) * _scale;
        else if (isFirst || turned || content is null) ResetView();
        else if (wasAtStart) MoveToStart();
        if (turned && content!.SelectedCommit is { } selected) BringIntoView(selected);
        UpdateTransition(turned ? null : oldContent, oldScene, (oldOffset - _offset) / _scale);
        InvalidateVisual();
    }

    /// <summary>Changes of the repository are animated, changes of the selection or the options are not.</summary>
    private void UpdateTransition(GraphContent? previous, GraphScene? scene, Vector shift)
    {
        var running = _transition;
        _transition = null;
        // The first unreachable commits are not new, they were only found later.
        if (_content is null || previous is not { State.IsComplete: true } || ReferenceEquals(previous.State, _content.State)) return;
        if (GetDuration(_content.View.Animation) is not { } duration || PrefersReducedMotion()) return;
        _transition = GraphTransition.Create(scene!, _scene!, shift, duration, Time);
        if (_transition is null && shift == default && running is { IsFinished: false })
        {
            // Only something that is not displayed has changed, e.g. the reflog.
            running.Retarget(_scene!);
            _transition = running;
        }
        RequestFrame();
    }

    private static TimeSpan? GetDuration(AnimationSpeed speed) => speed switch
    {
        AnimationSpeed.Off => null,
        AnimationSpeed.Slow => TimeSpan.FromMilliseconds(2000),
        AnimationSpeed.Fast => TimeSpan.FromMilliseconds(350),
        _ => TimeSpan.FromMilliseconds(700)
    };

    private void RequestFrame()
    {
        if (_isFrameRequested || _transition is null || TopLevel.GetTopLevel(this) is not { } window) return;
        _isFrameRequested = true;
        window.RequestAnimationFrame(_ =>
        {
            _isFrameRequested = false;
            InvalidateVisual();
            // After the end one more frame shows the final state.
            if (IsInTransition) RequestFrame();
        });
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

    /// <summary>Number of times the content was drawn.</summary>
    internal int RenderCount { get; private set; }

    public override void Render(DrawingContext context)
    {
        RenderCount++;
        // The whole area has to be painted to receive pointer events.
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        if (_content is null || _scene is null) return;
        var visible = new Rect(ToContent(default), ToContent(new Point(Bounds.Width, Bounds.Height))).Inflate(GraphScene.RowHeight);

        using var transform = context.PushTransform(Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset));
        // Text is unreadable and slow if it is very small.
        var painter = new GraphPainter(visible, showTexts: _scale * TextCache.FontSize >= 3);
        if (_transition is { IsFinished: true }) _transition = null;
        if (_transition is null) painter.Draw(context, _scene);
        else _transition.Draw(context, painter);
        if (_highlight is null) return;
        foreach (var node in _scene.Nodes)
            if (IsHighlighted(node)) painter.DrawMark(context, node);
        foreach (var label in _scene.Labels)
            if (IsHighlighted(label)) painter.DrawMark(context, label);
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
