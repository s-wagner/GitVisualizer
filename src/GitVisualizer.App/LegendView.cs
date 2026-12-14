using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GitVisualizer.Core;

namespace GitVisualizer.App;

/// <summary>Explains all shapes, lines and colors. The samples are drawn by the same code as the graph.</summary>
internal sealed class LegendView : StackPanel
{
    private const double SampleWidth = 104;
    private const double Middle = SampleWidth / 2;
    private const double LineY = 15;

    private static readonly GraphPainter Painter = new(new Rect(-1000, -1000, 2000, 2000), showTexts: true);
    private static readonly TextCache Texts = new();

    private sealed class Sample(Action<DrawingContext> draw) : Control
    {
        public override void Render(DrawingContext context) => draw(context);
    }

    public LegendView()
    {
        Spacing = 6;
        AddCaption("Commits");
        Add("A commit. The arrows lead to its parents.", context =>
        {
            DrawLine(context, 70, 2.5, null, Palette.Lanes[0]);
            DrawNode(context, x: 26);
        });
        Add("The line to the first parent of a merge commit is thicker than the lines to the others.", context =>
        {
            DrawLine(context, 90, 2.5, null, Palette.Lanes[0], y: 8, from: 14);
            DrawLine(context, 90, 1.3, null, Palette.Lanes[1], y: 22, from: 14);
        });
        Add("Dashed and pale: an unreachable commit. No ref leads to it any more.", context =>
        {
            DrawLine(context, 70, 2.5, DashStyle.Dash, Palette.Unreachable);
            DrawNode(context, pen: GraphScene.DashedPen, fill: Palette.Background, x: 26);
        });
        Add("The selected commit.", context =>
        {
            context.DrawRectangle(Palette.Selection, null, new RoundedRect(new Rect(6, 0, SampleWidth - 12, 30), 6));
            DrawNode(context, pen: GraphScene.SelectionPen, halo: Palette.Ancestor);
        });
        Add("With a light ring: an ancestor of the selected commit. Together they are its complete history.", context => DrawNode(context, halo: Palette.Ancestor));
        Add("With an orange frame: just changed or part of the selected event.", context =>
        {
            DrawNode(context);
            Painter.DrawMark(context, CreateNode(CommitNodeKind.Commit, Palette.Lanes[0], GraphScene.NodePen, null, Middle));
        });
        Add("A square: an entry of the stash.", context => DrawNode(context, CommitNodeKind.Stash));
        Add("Several commits that are collapsed. Click to show them.", context => DrawNode(context, CommitNodeKind.Section));
        Add("A short dotted line: the history continues, but the parent is not displayed.", context =>
        {
            context.DrawLine(new Pen(Palette.Lanes[0], 2, GraphScene.DottedStyle), new Point(26, LineY), new Point(60, LineY));
            DrawNode(context, x: 26);
        });
        Add("The colors only help to follow the lines. Commits do not belong to a branch.", context =>
        {
            for (var i = 0; i < Palette.Lanes.Length; i++) context.DrawRectangle(Palette.Lanes[i], null, new Rect(10 + i * 12, 7, 9, 16));
        });

        AddCaption("Refs");
        AddLabel("HEAD", GraphScene.HeadStyle, "Your current position. The branch beside it is the current one.");
        AddLabel("main", GraphScene.BranchStyle, "A branch.");
        AddLabel("main", GraphScene.UnbornStyle, "A branch that does not exist until the first commit.");
        AddLabel("origin/main", GraphScene.RemoteStyle, "A remote-tracking branch: the last known state of the remote.");
        AddLabel("main  ↑2  ↓1", GraphScene.BranchStyle, "2 commits ahead of the upstream and 1 behind.");
        AddLabel("v1.0", GraphScene.AnnotatedTagStyle, "With a thick border: an annotated tag.");
        AddLabel("test", GraphScene.TagStyle, "With a thin border: a lightweight tag.");
        AddLabel("stash@{0}", GraphScene.StashStyle, "The position of an entry in the stash, 0 is the newest.");
        AddLabel("notes/a", GraphScene.OtherRefStyle, "Any other ref.");
        AddLabel("HEAD of x", GraphScene.OtherHeadStyle, "HEAD of another worktree.");
        AddLabel("missing", GraphScene.NoticeStyle, "A note about missing parts of the history.");

        AddCaption("Objects");
        AddObject("+ tree 66f0", Palette.TreeFill, GraphScene.ObjectPen, 0, "A folder. Click the + to show its entries.");
        AddObject("blob 7898ab", Palette.Background, GraphScene.ObjectPen, 12, "The content of a file.");
        AddObject("tag 12ab34", Palette.TagFill, GraphScene.ObjectPen, 6, "An annotated tag.");
        AddObject("commit 9bc0", Palette.OtherFill, GraphScene.ObjectPen, 4, "A commit of a submodule.");
        AddObject("Index", Palette.IndexFill, GraphScene.ObjectPen, 0, "The index. Staged files are displayed one by one, all others are only counted.");
        AddLabel("pinned", GraphScene.PinStyle, "The objects of this commit stay visible.");
        AddObject("blob both", Palette.Background, GraphScene.ObjectPen, 12, "If two commits are pinned: used by both.");
        AddObject("blob new", Palette.BranchFill, GraphScene.NewObjectPen, 12, "Only used by the newer one.");
        AddObject("blob old", Palette.NoticeFill, GraphScene.OldObjectPen, 12, "Only used by the older one.");
        AddObject("blob 0858cd", Palette.Background, GraphScene.DashedPen, 12, "With a dashed border: an unreachable object.");
    }

    private void AddCaption(string text) => Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });

    private void Add(string text, Action<DrawingContext> draw)
    {
        var description = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(description, 1);
        Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("114,*"), MinHeight = 30,
            Children = { new Sample(draw) { Height = 30, VerticalAlignment = VerticalAlignment.Center }, description }
        });
    }

    private void AddLabel(string name, GraphScene.LabelStyle style, string text) => Add(text, context =>
    {
        var formatted = Texts.Get(name, style.Text);
        var position = new Point(Middle - formatted.Width / 2, LineY - formatted.Height / 2);
        var bounds = new Rect(position, new Size(formatted.Width, formatted.Height)).Inflate(new Thickness(5, 1));
        Painter.DrawAnyLabel(context, new GraphScene.Label(null, null, formatted, position, bounds, style, null, false));
    });

    private void AddObject(string name, IBrush fill, IPen pen, double radius, string text) => Add(text, context =>
    {
        context.DrawRectangle(fill, pen, new RoundedRect(new Rect(2, 3, SampleWidth - 4, 24), radius));
        var formatted = Texts.Get(name, Palette.Text, isHash: true);
        context.DrawText(formatted, new Point(10, LineY - formatted.Height / 2));
    });

    private static GraphScene.Node CreateNode(CommitNodeKind kind, IBrush fill, IPen pen, IBrush? halo, double x)
    {
        var id = ObjectId.Parse(new string('0', 40));
        var signature = new Signature("", "", default);
        return new GraphScene.Node(new Point(x, LineY), new CommitNode(new Commit(id, id, [], signature, signature, ""), [], 0, 0, false, kind, []), fill, pen, halo);
    }

    private static void DrawNode(
        DrawingContext context, CommitNodeKind kind = CommitNodeKind.Commit, IPen? pen = null, IBrush? fill = null, IBrush? halo = null, double x = Middle) =>
        Painter.DrawNode(context, CreateNode(kind, fill ?? Palette.Lanes[0], pen ?? GraphScene.NodePen, halo, x));

    private static void DrawLine(DrawingContext context, double to, double thickness, IDashStyle? dashes, IBrush brush, double y = LineY, double from = 26)
    {
        var (start, end) = (new Point(from, y), new Point(to, y));
        GraphPainter.DrawAnyLine(context, GraphScene.CreateLine(null, [start, start, end, end], new Pen(brush, thickness, dashes), "", brush, new Vector(1, 0)));
    }
}
