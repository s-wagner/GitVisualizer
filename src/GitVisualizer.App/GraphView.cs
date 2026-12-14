using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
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

    /// <summary>Part of an object that contains the sign for expanding it.</summary>
    private const double ToggleWidth = 24;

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
    private double _magnification = 1;

    public GraphView()
    {
        ClipToBounds = true;
        Focusable = true;
        AutomationProperties.SetHelpText(this, "Use the arrow keys to select commits, refs and objects.");
        UpdateAccessibleName();
    }

    /// <summary>Raised with null if the user clicks beside all elements.</summary>
    public event Action<Selection?>? Selected;

    public event Action<ObjectId>? SectionClicked;

    /// <summary>Raised with the tree whose entries should be displayed or hidden, null for the index.</summary>
    public event Action<ObjectId?>? ObjectToggled;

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
        UpdateAccessibleName();
        InvalidateVisual();
    }

    /// <summary>The graph is a single control, so its name tells which element is selected.</summary>
    private void UpdateAccessibleName()
    {
        var description = _content?.Selection switch
        {
            CommitSelection { Id: var id } => $"commit {id.ToShortString()} {_content.State.Commits[id].Subject}"
                + (_content.State.UnreachableCommits.Contains(id) ? ", unreachable" : "")
                + string.Concat(GetTargets(id).Select(target => ", " + Describe(target))),
            ObjectViewSelection => SelectedBox is { } box ? DescribeObject(box.Node) : "",
            { } selection => Describe(selection),
            _ => "nothing selected"
        };
        AutomationProperties.SetName(this, $"Commit graph, {description}");

        static string Describe(Selection selection) => selection switch
        {
            RefSelection { Name: var name } => Ref.GetShortName(name),
            HeadSelection { Worktree: { } worktree } => $"HEAD of worktree {worktree}",
            _ => "HEAD"
        };
    }

    private GraphScene.Box? SelectedBox =>
        _content?.Selection is ObjectViewSelection selection ? _scene?.Boxes.FirstOrDefault(box => selection.Matches(box.Node)) : null;

    private string DescribeObject(ObjectNode node)
    {
        var kind = node.Kind == ObjectNodeKind.Submodule ? "commit of a submodule" : node.Kind.ToString().ToLowerInvariant();
        var names = _content!.Objects.Edges.Where(edge => edge.Target == node && edge.Name.Length > 0).Select(edge => edge.Name).Distinct().ToList();
        string?[] parts =
        [
            $"{kind} {node.Id?.ToShortString()}".Trim(), names.Count > 0 ? string.Join(" and ", names) : null,
            node.CanToggle ? node.IsExpanded ? "expanded" : "collapsed" : null, node.IsDangling ? "unreachable" : null,
            node.Use switch { ObjectUse.Both => "in both commits", ObjectUse.OnlyNewer => "only in the newer commit", ObjectUse.OnlyOlder => "only in the older commit", _ => null }
        ];
        return string.Join(", ", parts.OfType<string>());
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    /// <summary>Refs and HEAD that are displayed beside a commit, in this order.</summary>
    private IEnumerable<Selection> GetTargets(ObjectId id) =>
        _scene?.Labels.Where(label => label.Commit == id && label.Target is RefSelection or HeadSelection).Select(label => label.Target!) ?? [];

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
    private double GetStartX(double width) => Math.Min(0, width - (_scene?.TotalWidth ?? 0) * _scale);

    private bool IsAtStart() => IsHorizontal ? _offset.X <= GetStartX(Bounds.Width) + 1 : _offset.Y >= -1;

    private void MoveToStart() => _offset = IsHorizontal ? new Vector(GetStartX(Bounds.Width), _offset.Y) : new Vector(_offset.X, 0);

    /// <summary>Displays everything larger, independent of the zoom chosen by the user.</summary>
    public void SetMagnification(double magnification)
    {
        Zoom(magnification / _magnification, default);
        _magnification = magnification;
    }

    public void ResetView()
    {
        _scale = _magnification;
        _offset = default;
        MoveToStart();
        InvalidateVisual();
    }

    public void FitToWindow()
    {
        if (_scene is not { Extent: { Width: > 0, Height: > 0 } extent } || Bounds.Width <= 0) return;
        _scale = Math.Clamp(Math.Min(Bounds.Width / extent.Width, Bounds.Height / extent.Height), MinScale, _magnification);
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
        if (!area.Contains(IsHorizontal || screen.X < 0 ? screen : screen.WithX(area.X))) Center(position);
    }

    /// <summary>Shows the selected object or its commit after the user has followed a link.</summary>
    public void BringSelectionIntoView()
    {
        if (SelectedBox is { } box) ScrollTo(ToScreen(box.Bounds).Inflate(16));
        else if (_content?.SelectedCommit is { } id) BringIntoView(id);
    }

    /// <summary>Returns false if the commit is not displayed.</summary>
    public bool Center(ObjectId id)
    {
        if (_scene?.FindCommit(id) is not { } position) return false;
        Center(position);
        return true;
    }

    /// <summary>Moves the view only as far as necessary.</summary>
    private void ScrollTo(ObjectId id)
    {
        if (_scene?.FindCommit(id) is not { } position) return;
        var margin = GraphScene.RowHeight * _scale * 0.8;
        var area = new Rect(ToScreen(position), default(Size)).Inflate(new Thickness(margin * 2, margin));
        // The texts on the right of the commits are more important than a commit in a lane that is far away.
        // Only if the objects were displayed before, it can be outside on the left.
        var x = area.Center.X < 0 ? _offset.X : 0;
        ScrollTo(IsHorizontal ? area : new Rect(x, area.Y, 0, area.Height));
    }

    private void ScrollTo(Rect area)
    {
        Pan(new Vector(GetShift(area.Left, area.Right, Bounds.Width), GetShift(area.Top, area.Bottom, Bounds.Height)));

        // If there is not enough room, the beginning is more important.
        static double GetShift(double start, double end, double size) => start < 0 || end - start > size ? -start : end > size ? size - end : 0;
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
        Draw(context, Bounds.Size, isAnimated: true);
    }

    /// <summary>Size of the visible part without the empty area beside and below the graph.</summary>
    internal Size ExportSize
    {
        get
        {
            if (_scene is null) return default;
            var end = ToScreen(new Point(_scene.Extent.Width, _scene.Extent.Height));
            return new Size(Math.Min(Bounds.Width, end.X), Math.Min(Bounds.Height, end.Y));
        }
    }

    /// <param name="isAnimated">False to draw the final state.</param>
    internal void Draw(DrawingContext context, Size size, bool isAnimated)
    {
        // The whole area has to be painted to receive pointer events.
        context.FillRectangle(Palette.Background, new Rect(size));
        if (_content is null || _scene is null) return;
        var visible = new Rect(ToContent(default), ToContent(new Point(size.Width, size.Height))).Inflate(GraphScene.RowHeight);

        using var transform = context.PushTransform(Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset));
        // Text is unreadable and slow if it is very small.
        var painter = new GraphPainter(visible, showTexts: _scale * TextCache.FontSize >= 3);
        if (_transition is { IsFinished: true }) _transition = null;
        if (_transition is null || !isAnimated) painter.Draw(context, _scene);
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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (SelectedBox is { } box && HandleObjectKey(e.Key, box))
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Up: if (IsHorizontal) SelectRef(1); else SelectCommit(-1); break;
            case Key.Down: if (IsHorizontal) SelectRef(-1); else SelectCommit(1); break;
            case Key.Left: if (IsHorizontal) SelectCommit(1); else SelectRef(-1); break;
            case Key.Right: if (IsHorizontal) SelectCommit(-1); else SelectRef(1); break;
            case Key.Add or Key.OemPlus: Zoom(1.2, center); break;
            case Key.Subtract or Key.OemMinus: Zoom(1 / 1.2, center); break;
            case Key.D0 or Key.NumPad0: ResetView(); break;
            case Key.Apps or Key.F10 when e.Key == Key.Apps || e.KeyModifiers == KeyModifiers.Shift:
                if (_content?.Selection is { } selection) MenuRequested?.Invoke(selection);
                break;
            default: return;
        }
        e.Handled = true;
    }

    /// <param name="distance">1 for the next older commit, -1 for the next newer one.</param>
    private void SelectCommit(int distance)
    {
        if (_content is not { } content) return;
        var nodes = content.History.Nodes;
        if (nodes.IsEmpty)
        {
            // Only HEAD is displayed.
            Selected?.Invoke(new HeadSelection(null));
            return;
        }
        // Without a selection the first step leads to the current commit.
        var row = content.SelectedCommit is { } id && content.History.ById.TryGetValue(id, out var node) ? Math.Clamp(node.Row + distance, 0, nodes.Length - 1)
            : content.State.Head.Target is { } head && content.History.ById.TryGetValue(head, out var current) ? current.Row : 0;
        var next = nodes[row].Commit.Id;
        Selected?.Invoke(new CommitSelection(next));
        ScrollTo(next);
    }

    private void SelectRef(int distance)
    {
        if (_content is not { SelectedCommit: { } id } content) return;
        List<Selection> targets = [new CommitSelection(id), .. GetTargets(id)];
        var index = targets.IndexOf(content.Selection!) + distance;
        // The objects are behind the last ref or, in the horizontal arrangement, below the commit.
        if (index == (IsHorizontal ? -1 : targets.Count) && _scene!.Boxes.FirstOrDefault(box => box.Node == FindRoot(id)) is { } root) SelectBox(root);
        else Selected?.Invoke(targets[Math.Clamp(index, 0, targets.Count - 1)]);
    }

    private ObjectNode? FindRoot(ObjectId commit) => _content!.Objects.Edges.FirstOrDefault(edge => edge.Commit?.Commit.Id == commit)?.Target;

    /// <summary>Moves along the edges with left and right and inside of a column with up and down.</summary>
    /// <returns>False if the key has the same meaning as without a selected object.</returns>
    private bool HandleObjectKey(Key key, GraphScene.Box box)
    {
        var (node, objects) = (box.Node, _content!.Objects);
        switch (key)
        {
            case Key.Enter or Key.Space:
                if (node.CanToggle) ObjectToggled?.Invoke(node.Id);
                return true;
            case Key.Right:
                if (objects.Edges.FirstOrDefault(edge => edge.Source == node && edge.Target.Kind != ObjectNodeKind.Summary) is { } child) SelectNode(child.Target);
                else if (node is { CanToggle: true, IsExpanded: false }) ObjectToggled?.Invoke(node.Id);
                return true;
            case Key.Left:
                if (objects.Edges.FirstOrDefault(edge => edge.Target == node) is { } parent)
                {
                    if (parent.Source is { } source) SelectNode(source);
                    else LeaveObjects(parent.Commit!);
                }
                else if (objects.Tags.FirstOrDefault(edge => edge.Tag == node) is { } tag) LeaveObjects(tag.Commit);
                return true;
            case Key.Up or Key.Down:
                var column = _scene!.Boxes.Where(other => other.Node.Column == node.Column && other.Node.Kind != ObjectNodeKind.Summary).OrderBy(other => other.Node.Y).ToList();
                var index = column.IndexOf(box) + (key == Key.Up ? -1 : 1);
                if (index >= 0 && index < column.Count) SelectBox(column[index]);
                else if (index < 0 && IsHorizontal && _content.SelectedCommit is { } id && _content.History.ById.TryGetValue(id, out var commit)) LeaveObjects(commit);
                return true;
            default:
                return false;
        }

        void SelectNode(ObjectNode target) => SelectBox(_scene!.Boxes.First(other => other.Node == target));

        void LeaveObjects(CommitNode commit)
        {
            Selected?.Invoke(new CommitSelection(commit.Commit.Id));
            ScrollTo(commit.Commit.Id);
        }
    }

    private void SelectBox(GraphScene.Box box)
    {
        Selected?.Invoke(ObjectViewSelection.Create(box.Node));
        ScrollTo(ToScreen(box.Bounds).Inflate(16));
    }

    private void Click(Point position)
    {
        if (_scene is null) return;
        if (_scene.Boxes.FirstOrDefault(box => box.Bounds.Contains(position)) is { } box)
        {
            // The sign at the beginning displays or hides the entries. The files that are only counted belong to the index.
            if (box.Node.CanToggle && position.X < box.Bounds.Left + ToggleWidth) ObjectToggled?.Invoke(box.Node.Id);
            else if (box.Node.Kind == ObjectNodeKind.Summary) ObjectToggled?.Invoke(null);
            else Selected?.Invoke(ObjectViewSelection.Create(box.Node));
            return;
        }
        if (FindNode(position) is { Kind: CommitNodeKind.Section } section) SectionClicked?.Invoke(section.Commit.Id);
        else Selected?.Invoke(FindElement(position));
    }

    private Selection? FindElement(Point position)
    {
        if (_scene is null) return null;
        if (_scene.Boxes.FirstOrDefault(box => box.Bounds.Contains(position)) is { } clicked) return ObjectViewSelection.Create(clicked.Node);
        if (_scene.Labels.FirstOrDefault(label => label.Target is not null && label.Bounds.Contains(position)) is { } found) return found.Target;
        return FindNode(position) is { Kind: not CommitNodeKind.Section } node ? new CommitSelection(node.Commit.Id) : null;
    }

    private CommitNode? FindNode(Point position) =>
        _scene!.Nodes.FirstOrDefault(node => _scene.GetCell(node.Center).Contains(position))?.Commit;
}
