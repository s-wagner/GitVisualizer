using Avalonia;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>
/// Movement from one scene to the next. Elements that exist in both slide to their new position, all others are
/// faded in or out. Changed elements are marked for a short time afterwards.
/// </summary>
internal sealed class GraphTransition
{
    /// <summary>With more changes nobody could follow the movement.</summary>
    public const int MaxChanges = 50;

    private static readonly TimeSpan MarkDuration = TimeSpan.FromMilliseconds(1500);

    private readonly GraphScene _from;
    private readonly Vector _shift;
    private readonly long _start;
    private readonly TimeSpan _duration;
    private readonly TimeProvider _time;
    private readonly bool _onlyFades;
    private readonly HashSet<object> _changed = [];
    private readonly Dictionary<object, GraphScene.Line> _lines;
    private readonly Dictionary<object, GraphScene.Label> _labels;
    private readonly Dictionary<ObjectId, GraphScene.Node> _nodes;
    private readonly Dictionary<object, GraphScene.Box> _boxes;
    private GraphScene _to;
    private HashSet<object> _keys = [];

    /// <param name="shift">Added to the old positions so that everything starts where it was on the screen.</param>
    private GraphTransition(GraphScene from, GraphScene to, Vector shift, TimeSpan duration, TimeProvider time)
    {
        _from = from;
        _shift = shift;
        _duration = duration;
        _time = time;
        _start = time.GetTimestamp();
        _lines = Index(from.Lines, line => line.Key);
        _labels = Index(from.Labels, label => label.Key);
        _boxes = Index(from.Boxes, GetKey);
        _nodes = from.Nodes.ToDictionary(node => node.Commit.Commit.Id);
        _to = to;
        Retarget(to);
        _onlyFades = CountChanges() > MaxChanges;
    }

    /// <summary>Returns null if both scenes show the same commits and refs.</summary>
    public static GraphTransition? Create(GraphScene from, GraphScene to, Vector shift, TimeSpan duration, TimeProvider time)
    {
        var result = new GraphTransition(from, to, shift, duration, time);
        return result.CountChanges() > 0 ? result : null;
    }

    /// <summary>Continues with a scene in which everything relevant is at the same position.</summary>
    public void Retarget(GraphScene to)
    {
        _to = to;
        _keys = [.. to.Lines.Select(line => line.Key).OfType<object>(), .. to.Labels.Select(label => label.Key).OfType<object>(),
            .. to.Nodes.Select(node => (object)node.Commit.Commit.Id), .. to.Boxes.Select(GetKey)];
    }

    public bool IsFinished => _time.GetElapsedTime(_start) >= _duration + (_onlyFades ? TimeSpan.Zero : MarkDuration);

    private static object GetKey(GraphScene.Box box) => GraphScene.GetKey(box.Node);

    private static Dictionary<object, T> Index<T>(IEnumerable<T> elements, Func<T, object?> getKey)
    {
        var result = new Dictionary<object, T>();
        foreach (var element in elements)
            if (getKey(element) is { } key) result.TryAdd(key, element);
        return result;
    }

    /// <summary>Counts new, removed and changed commits, refs and objects. Elements that only make room for others do not count.</summary>
    private int CountChanges()
    {
        _changed.Clear();
        foreach (var node in _to.Nodes)
        {
            var id = node.Commit.Commit.Id;
            if (!_nodes.TryGetValue(id, out var old) || old.Commit.IsUnreachable != node.Commit.IsUnreachable) _changed.Add(id);
        }
        foreach (var label in _to.Labels.Where(label => label.Target is not null))
        {
            // A branch also counts as changed if the distance to its upstream is different.
            if (!_labels.TryGetValue(label.Key!, out var old) || old.Commit != label.Commit || !ReferenceEquals(old.Text, label.Text)) _changed.Add(label.Key!);
        }
        foreach (var box in _to.Boxes)
        {
            if (!_boxes.TryGetValue(GetKey(box), out var old) || old.Node.IsDangling != box.Node.IsDangling) _changed.Add(GetKey(box));
        }
        return _changed.Count + _boxes.Keys.Count(key => !_keys.Contains(key)) + _nodes.Keys.Count(id => !_keys.Contains(id)) + _labels.Values.Count(label => label.Target is not null && !_keys.Contains(label.Key!));
    }

    /// <summary>Elements are drawn together with all others of the same opacity, because every change of the opacity is slow.</summary>
    private enum Layer { Old, Unchanged, New }

    public void Draw(DrawingContext context, GraphPainter painter)
    {
        var elapsed = _time.GetElapsedTime(_start);
        var linear = Math.Clamp(elapsed / _duration, 0, 1);
        var progress = linear * linear * (3 - 2 * linear);
        // In between both are fully visible, otherwise everything would become paler for a moment.
        var (fadeIn, fadeOut) = (Math.Min(1, progress * 2), Math.Min(1, 2 - progress * 2));
        var old = painter.Moved(_shift);
        if (_onlyFades)
        {
            using (context.PushOpacity(fadeOut))
            using (context.PushTransform(Matrix.CreateTranslation(_shift))) old.Draw(context, _from);
            using (context.PushOpacity(fadeIn)) painter.Draw(context, _to);
            return;
        }

        if (_to.SelectedNode is { } selected) painter.DrawSelection(context, _to, Move(selected));
        DrawLayers(DrawLines);
        var strength = elapsed <= _duration ? 1 : 1 - Math.Clamp((elapsed - _duration) / MarkDuration, 0, 1);
        using (context.PushOpacity(strength)) DrawMarks();
        DrawLayers(layer =>
        {
            DrawNodes(layer);
            DrawBoxes(layer);
            DrawLabels(layer);
        });

        void DrawLayers(Action<Layer> draw)
        {
            if (fadeOut > 0) using (context.PushOpacity(fadeOut)) draw(Layer.Old);
            draw(Layer.Unchanged);
            using (context.PushOpacity(fadeIn)) draw(Layer.New);
        }

        // Offset from the final to the current position.
        Vector GetOffset(Vector distance) => (distance + _shift) * (1 - progress);

        // Removed elements stay where they were.
        void DrawRemoved<T>(IEnumerable<T> elements, Func<T, object?> getKey, Action<T> draw)
        {
            using (context.PushTransform(Matrix.CreateTranslation(_shift)))
                foreach (var element in elements)
                    if (getKey(element) is not { } key || !_keys.Contains(key)) draw(element);
        }

        void DrawLines(Layer layer)
        {
            if (layer == Layer.Old) DrawRemoved(_from.Lines, line => line.Key, line => old.DrawLine(context, line));
            foreach (var line in _to.Lines)
            {
                var source = line.Key is null ? null : _lines.GetValueOrDefault(line.Key);
                if (source is null)
                {
                    if (layer == Layer.New) painter.DrawLine(context, line);
                    continue;
                }
                var isSame = source.Style.Equals(line.Style);
                if (isSame != (layer == Layer.Unchanged) || !painter.IsVisible(line.Bounds) && !old.IsVisible(source.Bounds)) continue;
                var styled = layer == Layer.Old ? line with { Pen = source.Pen, ArrowBrush = source.ArrowBrush ?? line.ArrowBrush } : line;
                // Most lines keep their form and need no calculation.
                var distance = source.Points[0] - line.Points[0];
                if (source.Points.Length != line.Points.Length || HasSameForm(source.Points, line.Points, distance))
                {
                    using (context.PushTransform(Matrix.CreateTranslation(GetOffset(distance)))) GraphPainter.DrawAnyLine(context, styled);
                    continue;
                }
                var points = line.Points.Select((point, i) => point + GetOffset(source.Points[i] - point)).ToArray();
                GraphPainter.DrawAnyLine(context, GraphScene.CreateLine(line.Key, points, styled.Pen, line.Style, styled.ArrowBrush, line.Direction));
            }
        }

        GraphScene.Node Move(GraphScene.Node node) =>
            _nodes.TryGetValue(node.Commit.Commit.Id, out var source) ? node with { Center = node.Center + GetOffset(source.Center - node.Center) } : node;

        void DrawNodes(Layer layer)
        {
            if (layer == Layer.Old) DrawRemoved(_from.Nodes, node => node.Commit.Commit.Id, node => old.DrawNode(context, node));
            foreach (var node in _to.Nodes)
            {
                var source = _nodes.GetValueOrDefault(node.Commit.Commit.Id);
                var isSame = source is not null && source.Commit.IsUnreachable == node.Commit.IsUnreachable;
                if (isSame != (layer == Layer.Unchanged)) continue;
                if (layer != Layer.Old) painter.DrawNode(context, Move(node));
                else if (source is not null) painter.DrawNode(context, source with { Center = Move(node).Center });
            }
        }

        void DrawBoxes(Layer layer)
        {
            if (layer == Layer.Old) DrawRemoved(_from.Boxes, GetKey, box => old.DrawBox(context, box));
            foreach (var box in _to.Boxes)
            {
                var source = _boxes.GetValueOrDefault(GetKey(box));
                if (layer != (source is null ? Layer.New : Layer.Unchanged)) continue;
                painter.DrawBox(context, MoveBox(box));
            }
        }

        GraphScene.Box MoveBox(GraphScene.Box box) => _boxes.TryGetValue(GetKey(box), out var source)
            ? box with { Bounds = box.Bounds.Translate(GetOffset(source.Bounds.TopLeft - box.Bounds.TopLeft)) } : box;

        GraphScene.Label MoveLabel(GraphScene.Label label)
        {
            if (label.Key is null || !_labels.TryGetValue(label.Key, out var source)) return label;
            var offset = GetOffset(source.Position - label.Position);
            return label with { Position = label.Position + offset, Bounds = label.Bounds.Translate(offset) };
        }

        void DrawLabels(Layer layer)
        {
            if (layer == Layer.Old) DrawRemoved(_from.Labels, label => label.Key, label => old.DrawLabel(context, label));
            foreach (var label in _to.Labels)
            {
                var source = label.Key is null ? null : _labels.GetValueOrDefault(label.Key);
                // The text of a commit that became unreachable is paler. Refs only change their position.
                var isSame = source is not null && (label.Style is not null || ReferenceEquals(source.Text, label.Text));
                if (isSame != (layer == Layer.Unchanged)) continue;
                var moved = MoveLabel(label);
                if (layer != Layer.Old) painter.DrawLabel(context, moved);
                else if (source is not null) painter.DrawLabel(context, moved with { Text = source.Text });
            }
        }

        void DrawMarks()
        {
            foreach (var node in _to.Nodes)
                if (_changed.Contains(node.Commit.Commit.Id)) painter.DrawMark(context, Move(node));
            foreach (var label in _to.Labels)
                if (label.Target is not null && _changed.Contains(label.Key!)) painter.DrawMark(context, MoveLabel(label));
            foreach (var box in _to.Boxes)
                if (_changed.Contains(GetKey(box))) painter.DrawMark(context, MoveBox(box));
        }
    }

    private static bool HasSameForm(Point[] first, Point[] second, Vector distance)
    {
        for (var i = 0; i < first.Length; i++)
            if (Math.Abs(first[i].X - second[i].X - distance.X) + Math.Abs(first[i].Y - second[i].Y - distance.Y) > 0.01) return false;
        return true;
    }
}
