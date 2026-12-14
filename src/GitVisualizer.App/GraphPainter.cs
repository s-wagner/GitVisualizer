using Avalonia;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Draws the elements of a scene that are inside of the visible area.</summary>
/// <param name="visible">Visible area in the coordinates of the scene.</param>
/// <param name="showTexts">False if they would be too small to be read.</param>
internal sealed class GraphPainter(Rect visible, bool showTexts)
{
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.Parse("#DDEBFF"));
    private static readonly IPen SelectedLabelPen = new Pen(new SolidColorBrush(Color.Parse("#0550AE")), 3);
    private static readonly IPen MarkPen = new Pen(new SolidColorBrush(Color.Parse("#E36209")), 3);

    /// <summary>Painter for a scene that is displayed at another position.</summary>
    public GraphPainter Moved(Vector shift) => new(visible.Translate(-shift), showTexts);

    // Straight lines have no extent in one direction, so they would not count as an intersection.
    public bool IsVisible(Rect bounds) =>
        bounds.Left <= visible.Right && bounds.Right >= visible.Left && bounds.Top <= visible.Bottom && bounds.Bottom >= visible.Top;

    public void Draw(DrawingContext context, GraphScene scene)
    {
        if (scene.SelectedNode is { } selected) DrawSelection(context, scene, selected);
        foreach (var line in scene.Lines) DrawLine(context, line);
        foreach (var node in scene.Nodes) DrawNode(context, node);
        foreach (var box in scene.Boxes) DrawBox(context, box);
        foreach (var label in scene.Labels) DrawLabel(context, label);
    }

    public void DrawSelection(DrawingContext context, GraphScene scene, GraphScene.Node node) =>
        context.DrawRectangle(SelectionBrush, null, new RoundedRect(scene.GetCell(node.Center), 6));

    public void DrawLine(DrawingContext context, GraphScene.Line line)
    {
        if (IsVisible(line.Bounds)) DrawAnyLine(context, line);
    }

    /// <summary>Draws the line even if it is outside of the visible area.</summary>
    public static void DrawAnyLine(DrawingContext context, GraphScene.Line line)
    {
        context.DrawGeometry(null, line.Pen, line.Geometry);
        if (line.Arrow is not null) context.DrawGeometry(line.ArrowBrush, null, line.Arrow);
    }

    public void DrawBox(DrawingContext context, GraphScene.Box box)
    {
        if (IsVisible(box.Bounds)) context.DrawRectangle(box.Fill, box.Pen, new RoundedRect(box.Bounds, box.Radius));
    }

    public void DrawLabel(DrawingContext context, GraphScene.Label label)
    {
        if (IsVisible(label.Bounds)) DrawAnyLabel(context, label);
    }

    /// <summary>Draws the text even if it is outside of the visible area.</summary>
    public void DrawAnyLabel(DrawingContext context, GraphScene.Label label)
    {
        if (!showTexts) return;
        if (label.Style is { } style)
            context.DrawRectangle(style.Fill, label.IsSelected ? SelectedLabelPen : style.Border, new RoundedRect(label.Bounds, style.Radius));
        context.DrawText(label.Text, label.Position);
    }

    /// <summary>Emphasizes a commit with a ring.</summary>
    public void DrawMark(DrawingContext context, GraphScene.Node node)
    {
        if (!visible.Contains(node.Center)) return;
        context.DrawEllipse(null, MarkPen, node.Center, GraphScene.CommitRadius + 5, GraphScene.CommitRadius + 5);
    }

    /// <summary>Emphasizes a label with a frame.</summary>
    public void DrawMark(DrawingContext context, GraphScene.Label label)
    {
        if (!showTexts) return;
        context.DrawRectangle(null, MarkPen, new RoundedRect(label.Bounds.Inflate(3), (label.Style?.Radius ?? 0) + 3));
    }

    public void DrawNode(DrawingContext context, GraphScene.Node node)
    {
        const double radius = GraphScene.CommitRadius;
        if (!visible.Contains(node.Center)) return;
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
}
