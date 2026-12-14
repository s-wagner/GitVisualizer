using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitVisualizer.App;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.Tests;

/// <summary>Tests that depend on time do not run together with others.</summary>
[CollectionDefinition(nameof(TimingCollection), DisableParallelization = true)]
public class TimingCollection;

/// <summary>Uses the window without a screen. Pictures are saved if GITVISUALIZER_TEST_PICTURES names a directory.</summary>
[Collection(nameof(TimingCollection))]
public class WindowTests(ITestOutputHelper output)
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(WindowTests)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var time = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(20), "The window does not show the expected state.");
            await Task.Delay(20);
        }
    }

    private static string GetStatus(MainWindow window) => window.FindControl<TextBlock>("StatusText")!.Text ?? "";

    private static string GetNotice(MainWindow window) => window.FindControl<SelectableTextBlock>("NoticeText")!.Text ?? "";

    private static GraphView GetGraph(MainWindow window) => window.FindControl<GraphView>("Graph")!;

    private static DetailsView GetDetails(MainWindow window) => window.FindControl<DetailsView>("Details")!;

    private static void Click(MainWindow window, Point positionInGraph)
    {
        var position = GetGraph(window).TranslatePoint(positionInGraph, window)!.Value;
        window.MouseDown(position, MouseButton.Left);
        window.MouseUp(position, MouseButton.Left);
    }

    /// <summary>The boxes are in a flyout that is not part of the window until it is opened.</summary>
    private static CheckBox FindBox(MainWindow window, string name) => window.FindControl<CheckBox>(name)!;

    private static byte[] TakePicture(MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        if (Environment.GetEnvironmentVariable("GITVISUALIZER_TEST_PICTURES") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name + ".png"), stream.ToArray());
        return stream.ToArray();
    }

    [Fact]
    public async Task ShowsChangesAndObjects()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        await Session.Value.Dispatch(async () =>
        {
            var window = new MainWindow { Width = 1400, Height = 620 };
            window.Show();
            FindBox(window, "DetailsBox").IsChecked = false; // The objects need the space.
            await window.OpenAsync(repository.BaseDirectory);
            Assert.Contains("not inside a Git repository", GetNotice(window));
            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("No commits yet"));

            repository.Write("src/main.c", "int main() { return 0; }\n");
            repository.Write("src/util/copy.c", "same\n");
            repository.Write("src/util/copy2.c", "same\n");
            repository.Commit("Initial commit", "README.md");
            repository.Git("tag", "-a", "v1.0", "-m", "Version");
            repository.Git("add", ".");
            repository.Git("commit", "-q", "-m", "Add sources");
            repository.Git("update-ref", "refs/remotes/origin/main", "HEAD");
            repository.Git("switch", "-q", "-c", "feature");
            repository.Commit("Add login", "login.c");
            repository.Commit("Fix login", "login.c");
            repository.Git("switch", "-q", "main");
            repository.Commit("Update readme", "README.md");
            repository.Git("merge", "-q", "--no-ff", "-m", "Merge feature", "feature");
            repository.Commit("Wrong mesage", "notes.txt");
            await WaitUntilAsync(() => GetStatus(window).Contains("7 commits, 0 unreachable"));
            var before = TakePicture(window, "1-history");

            repository.Git("commit", "-q", "--amend", "-m", "Correct message");
            foreach (var content in new[] { "first\n", "second\n" })
            {
                repository.Write("staged.txt", content);
                repository.Git("add", "staged.txt");
            }
            await WaitUntilAsync(() => GetStatus(window).Contains("8 commits, 1 unreachable"));
            Assert.NotEqual(before, TakePicture(window, "2-amend"));

            window.FindControl<CheckBox>("ObjectsBox")!.IsChecked = true;
            var graph = window.GetVisualDescendants().OfType<GraphView>().Single();
            await WaitUntilAsync(() => graph.HasObject(node => node is { Kind: Core.ObjectNodeKind.Tree, Column: 1 }));
            TakePicture(window, "3-objects");

            // A click expands the tree in the column beside the root tree.
            var tree = graph.FindObject(node => node is { Kind: Core.ObjectNodeKind.Tree, Column: 1 });
            var position = graph.TranslatePoint(tree.TopLeft + new Vector(12, 12), window)!.Value;
            window.MouseDown(position, MouseButton.Left);
            window.MouseUp(position, MouseButton.Left);
            await WaitUntilAsync(() => graph.HasObject(node => node is { Kind: Core.ObjectNodeKind.Tree, Column: 2 }));
            TakePicture(window, "4-expanded");
            var inner = graph.TranslatePoint(graph.FindObject(node => node is { Kind: Core.ObjectNodeKind.Tree, Column: 2 }).TopLeft + new Vector(12, 12), window)!.Value;
            window.MouseDown(inner, MouseButton.Left);
            window.MouseUp(inner, MouseButton.Left);

            window.FindControl<CheckBox>("IndexBox")!.IsChecked = true;
            window.FindControl<CheckBox>("DanglingBox")!.IsChecked = true;
            await WaitUntilAsync(() => graph.HasObject(node => node.Kind == Core.ObjectNodeKind.Index)
                && graph.HasObject(node => node.IsDangling) && graph.HasObject(node => node.Column == 3));
            graph.FitToWindow();
            TakePicture(window, "5-index-and-unreachable");

            window.Close();
            return true; // With a result, the dispatcher waits for the end of the task.
        }, CancellationToken.None);
    }

    private static Task RunAsync(Func<Task> action) => Session.Value.Dispatch(async () =>
    {
        await action();
        return true; // With a result, the dispatcher waits for the end of the task.
    }, CancellationToken.None);

    [Fact]
    public async Task ShowsRefsDetailsAndArrangements()
    {
        using var origin = TestRepository.Create(GitExecutable.All[0]);
        for (var i = 1; i <= 9; i++) origin.Commit($"Commit {i}", $"file{i}.txt");
        var repository = origin.At(Path.Combine(origin.BaseDirectory, "clone"));
        origin.Git("clone", "-q", origin.Root, repository.Root);
        repository.Git("tag", "light");
        repository.Git("tag", "-a", "v1.0", "-m", "First version");
        repository.Git("tag", "a-tree", "HEAD^{tree}");
        repository.Git("switch", "-q", "-c", "feature/with-a-very-long-name");
        repository.Git("mv", "file1.txt", "renamed.txt");
        var feature = repository.Commit("Rename a file", "new.txt");
        repository.Git("switch", "-q", "main");
        repository.Commit("Local work");
        var merge = repository.Git("merge", "-q", "--no-ff", "-m", "Merge feature", "feature/with-a-very-long-name") + repository.Git("rev-parse", "HEAD");
        repository.Write("file.txt", "stashed\n");
        repository.Git("stash", "push", "-q", "-m", "Not finished");
        var linked = repository.At(Path.Combine(origin.BaseDirectory, "linked"));
        repository.Git("worktree", "add", "-q", "--detach", linked.Root, "HEAD~1");
        var lost = repository.Commit("Lost");
        repository.Git("reset", "-q", "--hard", "HEAD~1");

        await RunAsync(async () =>
        {
            var window = new MainWindow { Width = 1300, Height = 620 };
            window.Show();
            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("1 unreachable"));
            var graph = GetGraph(window);
            var details = GetDetails(window);
            Assert.Contains("a-tree", GetStatus(window));
            TakePicture(window, "10-refs");

            Click(window, graph.FindLabel(new RefSelection("refs/heads/main"))!.Value.Center);
            await WaitUntilAsync(() => details.AllText.Contains("Branch main"));
            Assert.Contains("3 commits ahead.", details.AllText);
            Assert.Contains("last known state of the remote", details.AllText);
            TakePicture(window, "11-branch");

            Click(window, graph.FindCommit(Core.ObjectId.Parse(merge))!.Value);
            await WaitUntilAsync(() => details.AllText.Contains("new.txt"));
            Assert.Contains("file1.txt → renamed.txt", details.AllText);
            Assert.Contains("first parent", details.AllText);
            Assert.DoesNotContain("ada@example.com", details.AllText);
            FindBox(window, "EmailBox").IsChecked = true;
            await WaitUntilAsync(() => details.AllText.Contains("ada@example.com"));
            TakePicture(window, "12-merge");

            details.FollowLink($"{feature[..7]} Rename a file");
            await WaitUntilAsync(() => details.AllText.Contains(feature));
            Assert.Contains(Core.ObjectId.Parse(feature), graph.Content!.Ancestors);
            Assert.DoesNotContain(Core.ObjectId.Parse(merge), graph.Content!.Ancestors);

            var copy = details.GetVisualDescendants().OfType<Button>().First(button => button.Content as string == "Copy hash");
            copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            string? copied = null;
            for (var i = 0; i < 100 && copied != feature; i++)
            {
                await Task.Delay(20);
                copied = await window.Clipboard!.TryGetTextAsync();
            }
            Assert.Equal(feature, copied);

            Click(window, graph.FindLabel(new RefSelection("refs/tags/v1.0"))!.Value.Center);
            await WaitUntilAsync(() => details.AllText.Contains("First version"));
            Click(window, graph.FindLabel(new HeadSelection("linked"))!.Value.Center);
            await WaitUntilAsync(() => details.AllText.Contains("HEAD of worktree linked"));
            Click(window, graph.FindCommit(graph.Content!.State.Stashes[0])!.Value);
            await WaitUntilAsync(() => details.AllText.Contains("Stash entry 0"));

            // Collapsed commits become visible again if they are selected.
            FindBox(window, "CollapseBox").IsChecked = true;
            await WaitUntilAsync(() => graph.Content!.History.Nodes.Any(node => node.Kind == Core.CommitNodeKind.Section));
            var section = graph.Content!.History.Nodes.Single(node => node.Kind == Core.CommitNodeKind.Section);
            TakePicture(window, "13-collapsed");
            Click(window, graph.FindCommit(section.Commit.Id)!.Value);
            await WaitUntilAsync(() => graph.Content!.History.Nodes.All(node => node.Kind != Core.CommitNodeKind.Section));

            foreach (var name in new[] { "TagsBox", "UnreachableBox" }) FindBox(window, name).IsChecked = false;
            await WaitUntilAsync(() => graph.FindLabel(new RefSelection("refs/tags/v1.0")) is null && graph.FindCommit(Core.ObjectId.Parse(lost)) is null);
            foreach (var name in new[] { "TagsBox", "UnreachableBox", "HorizontalBox" }) FindBox(window, name).IsChecked = true;
            await WaitUntilAsync(() => graph.Content!.View.IsHorizontal && graph.FindCommit(Core.ObjectId.Parse(lost)) is not null);
            // The newest commit is on the right.
            var nodes = graph.Content!.History.Nodes;
            Assert.True(graph.FindCommit(nodes[0].Commit.Id)!.Value.X > graph.FindCommit(nodes[^1].Commit.Id)!.Value.X);
            Assert.InRange(graph.FindCommit(nodes[0].Commit.Id)!.Value.X, 0, graph.Bounds.Width);
            Click(window, graph.FindCommit(Core.ObjectId.Parse(merge))!.Value);
            await WaitUntilAsync(() => details.AllText.Contains(merge));
            TakePicture(window, "14-horizontal");
            graph.FitToWindow();
            TakePicture(window, "15-horizontal-fit");
            window.Close();
        });
    }

    private static double GetContrast(IBrush first, IBrush second)
    {
        var (a, b) = (GetLuminance(first), GetLuminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

        static double GetLuminance(IBrush brush)
        {
            var color = ((ISolidColorBrush)brush).Color;
            return 0.2126 * GetLinear(color.R) + 0.7152 * GetLinear(color.G) + 0.0722 * GetLinear(color.B);
        }

        static double GetLinear(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }

    [Fact]
    public async Task ColorsAreReadable() => await RunAsync(() =>
    {
        (string Name, IBrush Text, IBrush Fill)[] texts =
        [
            .. new[] { Palette.Background, Palette.Panel, Palette.Selection, Palette.MarkedRow, Palette.BranchFill, Palette.TagFill, Palette.StashFill, Palette.OtherFill, Palette.IndexFill, Palette.TreeFill }
                .Select((fill, i) => ($"text {i}", Palette.Text, fill)),
            ("pale", Palette.PaleText, Palette.Background), ("pale on panel", Palette.PaleText, Palette.Panel), ("pale on selection", Palette.PaleText, Palette.Selection),
            ("link", Palette.Accent, Palette.Background), ("link on panel", Palette.Accent, Palette.Panel), ("head", Palette.Background, Palette.Text),
            ("notice", Palette.NoticeText, Palette.NoticeFill), ("notice bar", Palette.Text, Palette.NoticeFill),
            .. new[] { Palette.Added, Palette.Modified, Palette.Deleted, Palette.Accent, Palette.PaleText }.SelectMany((brush, i) =>
                new[] { ($"status {i}", brush, Palette.Background), ($"marked status {i}", brush, Palette.MarkedRow) })
        ];
        // Graphical elements need less contrast than text.
        (string Name, IBrush Line, IBrush Fill)[] lines =
        [
            ("branch", Palette.BranchBorder, Palette.Background), ("tag", Palette.TagBorder, Palette.Background), ("stash", Palette.StashBorder, Palette.Background),
            ("mark", Palette.Mark, Palette.Background), ("dashed", Palette.PaleText, Palette.Background),
            .. Palette.Lanes.Select((lane, i) => ($"lane {i}", lane, Palette.Background))
        ];
        var isDark = Palette.IsDark;
        var failures = new List<string>();
        foreach (var theme in new[] { false, true })
        {
            Palette.SetTheme(theme);
            foreach (var (name, text, fill) in texts) if (GetContrast(text, fill) < 4.5) failures.Add($"{name}, dark {theme}: {GetContrast(text, fill):F2}");
            foreach (var (name, line, fill) in lines) if (GetContrast(line, fill) < 3) failures.Add($"{name}, dark {theme}: {GetContrast(line, fill):F2}");
        }
        Palette.SetTheme(isDark);
        Assert.Empty(failures);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task HelpPresentationAndLayout()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        for (var i = 1; i <= 4; i++) repository.Commit($"Commit {i}");
        repository.Git("tag", "v1");
        repository.Git("branch", "other", "HEAD~1");
        var store = new SettingsStore(Path.Combine(repository.BaseDirectory, ".gitvisualizer"));
        await RunAsync(async () =>
        {
            var window = new MainWindow(store);
            window.Show();
            var help = window.FindControl<HelpView>("Help")!;
            var start = window.FindControl<StartView>("Start")!;
            var details = GetDetails(window);
            var graph = GetGraph(window);
            var events = window.FindControl<EventsView>("Events")!;
            var grid = window.FindControl<Grid>("ContentGrid")!;
            graph.PrefersReducedMotion = () => true;
            void PressKey(PhysicalKey key) => window.KeyPressQwerty(key, RawInputModifiers.None);
            static void Press(Control parent, string text) => parent.GetVisualDescendants().OfType<Button>()
                .First(button => VisualTexts.Get(button).Contains(text)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

            // Help is available without a repository.
            Assert.True(start.IsVisible && !details.IsVisible && !events.IsVisible);
            TakePicture(window, "70-start");
            PressKey(PhysicalKey.F1);
            Assert.Contains("Presentation", help.AllText, StringComparison.OrdinalIgnoreCase);
            TakePicture(window, "71-help");
            Press(help, "Legend: shapes, lines and colors");
            window.Height = 1500;
            TakePicture(window, "72-legend");
            window.Height = 760;
            Press(help, "← Back");
            Press(help, "Glossary: terms of Git");
            TakePicture(window, "73-glossary");
            Press(help, "Branch");
            Assert.Contains("movable pointer", help.AllText);
            Press(help, "HEAD");
            Assert.Contains("where you are", help.AllText);
            Press(help, "← Back");
            Assert.Contains("movable pointer", help.AllText);
            PressKey(PhysicalKey.F1);
            Assert.False(help.IsVisible);

            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("4 commits, 0"));
            Assert.True(!start.IsVisible && details.IsVisible);
            window.UpdateLayout();
            Assert.Equal(760, window.Height);
            Assert.Equal(340, details.Bounds.Width);

            // Along the history with the keyboard.
            graph.Focus(NavigationMethod.Tab);
            string? Name() => Avalonia.Automation.AutomationProperties.GetName(graph);
            Assert.Equal("Commit graph, nothing selected", Name());
            PressKey(PhysicalKey.ArrowDown);
            await WaitUntilAsync(() => Name()!.Contains("Commit 4"));
            Assert.EndsWith("Commit 4, main, HEAD, v1", Name());
            TakePicture(window, "74-keyboard");
            PressKey(PhysicalKey.ArrowDown);
            await WaitUntilAsync(() => Name()!.Contains("Commit 3, other"));
            PressKey(PhysicalKey.ArrowRight);
            await WaitUntilAsync(() => Name() == "Commit graph, other");
            Assert.Contains("What is this?", details.AllText);
            Assert.Contains("git switch makes it the current one", details.AllText);
            PressKey(PhysicalKey.ArrowRight);
            PressKey(PhysicalKey.ArrowUp);
            await WaitUntilAsync(() => Name()!.Contains("Commit 4"));
            PressKey(PhysicalKey.ArrowUp);
            PressKey(PhysicalKey.Escape);
            await WaitUntilAsync(() => Name()!.Contains("nothing selected"));

            // An event is explained until something else is selected.
            repository.Git("reset", "-q", "--hard", "HEAD~2");
            await WaitUntilAsync(() => events.Events.Length > 0);
            events.SelectedEvent = events.Events.First(item => item.Kind == EventKind.BranchMovedBack);
            Assert.True(help.IsVisible && !details.IsVisible);
            Assert.Contains("points to an earlier commit", help.AllText);
            TakePicture(window, "75-event");
            Press(help, "main");
            await WaitUntilAsync(() => Name() == "Commit graph, main");
            Assert.True(details.IsVisible && !help.IsVisible && events.SelectedEvent is null);
            Press(details, "branch");
            Assert.Contains("movable pointer", help.AllText);
            PressKey(PhysicalKey.Escape);
            Press(window.FindControl<IndexView>("Files")!, "What is this?");
            Assert.Contains("does not display the working directory", help.AllText);
            TakePicture(window, "76-index");
            PressKey(PhysicalKey.Escape);
            Assert.Equal("Commit graph, main", Name());
            TakePicture(window, "77-explanation");
            FindBox(window, "ExplanationsBox").IsChecked = false;
            await WaitUntilAsync(() => !details.AllText.Contains("What is this?"));

            // The presentation mode changes only the display.
            TakePicture(window, "78-before");
            PressKey(PhysicalKey.F11);
            repository.Commit("Presented");
            var text = window.FindControl<TextBlock>("LastEventText")!;
            await WaitUntilAsync(() => text.Text!.StartsWith("New commit"));
            TakePicture(window, "79-presentation");
            Assert.Equal(grid.Bounds.Height, graph.Bounds.Height);
            Assert.Equal(window.Width, graph.Bounds.Width);
            PressKey(PhysicalKey.Escape);
            window.UpdateLayout();
            Assert.Equal(340, details.Bounds.Width);
            Assert.NotEqual(grid.Bounds.Height, graph.Bounds.Height);
            repository.Git("reset", "-q", "--hard", "HEAD~1");
            await WaitUntilAsync(() => GetStatus(window).Contains("5 commits, 1 unreachable"));

            // Everything stays usable in both themes and all sizes.
            FindBox(window, "ExplanationsBox").IsChecked = true;
            window.FindControl<ComboBox>("ThemeBox")!.SelectedItem = ColorTheme.Dark;
            Assert.True(Palette.IsDark);
            events.SelectedEvent = events.Events[0];
            TakePicture(window, "80-dark");
            PressKey(PhysicalKey.F1);
            Press(help, "Legend: shapes, lines and colors");
            window.Height = 1500;
            TakePicture(window, "81-dark-legend");
            PressKey(PhysicalKey.Escape);
            (window.Width, window.Height) = (640, 600);
            TakePicture(window, "82-narrow");
            Assert.True(details.Bounds.Width <= 320 && graph.Bounds.Width >= 300);
            (window.Width, window.Height) = (1200, 760);
            window.FindControl<ComboBox>("ScaleBox")!.SelectedIndex = 2;
            var button = window.FindControl<Button>("ViewButton")!;
            button.Flyout!.ShowAt(button);
            TakePicture(window, "83-scale-150");
            button.Flyout.Hide();
            window.FindControl<ComboBox>("ScaleBox")!.SelectedIndex = ViewOptions.Scales.Length - 1;
            TakePicture(window, "84-scale-250");
            Assert.True(graph.Bounds.Height > 30, $"The graph is only {graph.Bounds.Height} high.");
            window.FindControl<ComboBox>("ScaleBox")!.SelectedIndex = 1;
            window.UpdateLayout();
            Click(window, graph.FindCommit(graph.Content!.State.Head.Target!.Value)!.Value);
            await WaitUntilAsync(() => Name()!.Contains("Commit 2"));

            // The arrangement is restored by the next window.
            (window.Width, window.Height) = (1100, 720);
            grid.ColumnDefinitions[2].Width = new GridLength(300);
            window.UpdateLayout();
            Click(window, new Point(graph.Bounds.Width - 5, 5));
            var shares = (graph.Bounds.Height, events.Bounds.Height);
            window.Close();

            var next = new MainWindow(store);
            next.Show();
            await next.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(next).Contains("unreachable"));
            next.UpdateLayout();
            Assert.Equal((1100, 720), (next.Width, next.Height));
            Assert.Equal(300, GetDetails(next).Bounds.Width);
            Assert.Equal(shares.Item1, GetGraph(next).Bounds.Height, 3.0);
            Assert.Equal(shares.Item2, next.FindControl<EventsView>("Events")!.Bounds.Height, 3.0);
            Assert.True(Palette.IsDark);
            next.FindControl<ComboBox>("ThemeBox")!.SelectedItem = ColorTheme.Light;
            Assert.False(Palette.IsDark);
            next.Close();
        });
    }

    [Fact]
    public async Task ExportsPictures()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        for (var i = 1; i <= 4; i++) repository.Commit($"Commit {i} <&>");
        repository.Git("branch", "feature", "HEAD~1");
        repository.Git("commit", "-q", "--amend", "-m", "Amended ü");
        var target = Environment.GetEnvironmentVariable("GITVISUALIZER_TEST_PICTURES") is { Length: > 0 } pictures ? pictures : repository.BaseDirectory;
        await RunAsync(async () =>
        {
            var window = new MainWindow { Width = 1000, Height = 700 };
            window.Show();
            GetGraph(window).PrefersReducedMotion = () => true;
            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("5 commits, 1 unreachable"));
            window.UpdateLayout();

            foreach (var path in new[] { Path.Combine(repository.Root, "graph.png"), Path.Combine(repository.Root, ".git", "graph.svg") })
            {
                await window.ExportAsync(path);
                Assert.Contains("never changes the opened repository", GetNotice(window));
                Assert.False(File.Exists(path));
            }
            await window.ExportAsync(Path.Combine(repository.BaseDirectory, "missing", "graph.png"));
            Assert.Contains("The picture was not saved", GetNotice(window));

            var size = GetGraph(window).ExportSize;
            var png = Path.Combine(target, "90-export.png");
            await window.ExportAsync(png);
            Assert.Equal("", GetNotice(window));
            using (var bitmap = new Avalonia.Media.Imaging.Bitmap(png))
                Assert.Equal(new PixelSize((int)Math.Ceiling(size.Width * 2), (int)Math.Ceiling(size.Height * 2)), bitmap.PixelSize);

            var svg = Path.Combine(target, "91-export.svg");
            await window.ExportAsync(svg);
            var root = System.Xml.Linq.XDocument.Load(svg).Root!;
            Assert.Equal("svg", root.Name.LocalName);
            Assert.True(root.Descendants().Count() > 20);
            Assert.DoesNotContain(root.Descendants(), element => element.Name.LocalName == "image");
            window.Close();
        });
    }

    [Fact]
    public async Task ExploresObjects()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Write("src/main.c", "int main() { return 0; }\n");
        repository.Write("copy1.txt", "same\n");
        repository.Write("copy2.txt", "same\n");
        repository.Git("add", ".");
        repository.Commit("One", "readme.md", "# Title\n");
        repository.Git("tag", "-a", "v1", "-m", "Version");
        var first = ObjectId.Parse(repository.Git("rev-parse", "HEAD"));
        repository.Commit("Two", "readme.md", "# Other title\n");
        var second = ObjectId.Parse(repository.Git("rev-parse", "HEAD"));
        ObjectId Find(string name) => ObjectId.Parse(repository.Git("rev-parse", name));
        await RunAsync(async () =>
        {
            var window = new MainWindow { Width = 1400, Height = 800 };
            window.Show();
            var (graph, details) = (GetGraph(window), GetDetails(window));
            graph.PrefersReducedMotion = () => true;
            string Name() => Avalonia.Automation.AutomationProperties.GetName(graph)!["Commit graph, ".Length..];
            void PressKey(PhysicalKey key) => window.KeyPressQwerty(key, RawInputModifiers.None);
            async Task PressUntil(PhysicalKey key, string name)
            {
                PressKey(key);
                await WaitUntilAsync(() => Name().StartsWith(name));
            }

            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("2 commits, 0"));
            FindBox(window, "FilesBox").IsChecked = false;
            Assert.False(FindBox(window, "IndexBox").IsEnabled);
            graph.Focus(NavigationMethod.Tab);
            PressKey(PhysicalKey.F9);
            // HEAD is selected, so the objects of later commits will appear as well.
            await WaitUntilAsync(() => graph.HasObject(node => node.Kind == ObjectNodeKind.Tree) && Name() == "HEAD");

            // Two names lead to the same blob.
            var copy = Find("HEAD:copy1.txt");
            Assert.Equal(["copy1.txt", "copy2.txt"], graph.Content!.Objects.Edges.Where(edge => edge.Target.Id == copy).Select(edge => edge.Name));
            Click(window, graph.FindObject(node => node.Id == copy).Center);
            await WaitUntilAsync(() => details.AllText.EndsWith("same"));
            Assert.Contains("Git stores it only once", details.AllText);
            Assert.Contains("5 bytes", details.AllText);
            Assert.Contains(copy.ToString(), details.AllText);
            Assert.Equal(second, graph.Content.SelectedCommit);
            TakePicture(window, "100-blob");
            details.FollowLink($"copy2.txt in tree {Find("HEAD:").ToShortString()}");
            await WaitUntilAsync(() => Name() == $"tree {Find("HEAD:").ToShortString()}" && details.AllText.Contains("100644 blob"));
            Assert.Contains($"040000 tree {Find("HEAD:src").ToShortString()} src", details.AllText);

            // The same with the keyboard, from the commit through the refs to the objects and back.
            PressKey(PhysicalKey.Escape);
            await WaitUntilAsync(() => Name() == "HEAD");
            // Every step needs a name that differs from the previous one, otherwise the next key comes too early.
            var root = $"tree {Find("HEAD:").ToShortString()}";
            await PressUntil(PhysicalKey.ArrowRight, root);
            await PressUntil(PhysicalKey.ArrowRight, "blob " + copy.ToShortString() + ", copy1.txt and copy2.txt");
            await PressUntil(PhysicalKey.ArrowDown, $"blob {Find("HEAD:readme.md").ToShortString()}");
            await PressUntil(PhysicalKey.ArrowDown, $"tree {Find("HEAD:src").ToShortString()}, src, collapsed");
            PressKey(PhysicalKey.Enter);
            await WaitUntilAsync(() => Name().EndsWith("src, expanded"));
            await PressUntil(PhysicalKey.ArrowRight, $"blob {Find("HEAD:src/main.c").ToShortString()}, main.c");
            TakePicture(window, "101-keyboard");
            await PressUntil(PhysicalKey.ArrowLeft, "tree");
            PressKey(PhysicalKey.Space);
            await WaitUntilAsync(() => Name().EndsWith("src, collapsed"));
            await PressUntil(PhysicalKey.ArrowLeft, root);
            await PressUntil(PhysicalKey.ArrowLeft, "commit " + second.ToShortString());
            Assert.InRange(graph.FindCommit(second)!.Value.X, 0, 100);

            // A selected object that disappears leads back to the commit.
            Click(window, graph.FindObject(node => node.Id == copy).Center);
            await WaitUntilAsync(() => Name().StartsWith("blob"));
            PressKey(PhysicalKey.F9);
            await WaitUntilAsync(() => Name().StartsWith("commit " + second.ToShortString()));
            Assert.Empty(graph.Content!.Objects.Nodes);
            PressKey(PhysicalKey.F9);

            // A staged file is already a blob, and the previous version is lost.
            FindBox(window, "IndexBox").IsChecked = true;
            FindBox(window, "DanglingBox").IsChecked = true;
            foreach (var content in new[] { "first\n", "second\n" })
            {
                repository.Write("staged.txt", content);
                repository.Git("add", "staged.txt");
            }
            var staged = Find(":staged.txt");
            await WaitUntilAsync(() => graph.HasObject(node => node.Id == staged) && graph.HasObject(node => node.IsDangling));
            Assert.Equal("4 unchanged files", graph.Content!.Objects.Nodes.Single(node => node.Kind == ObjectNodeKind.Summary).Text);
            Click(window, graph.FindObject(node => node.IsDangling).Center);
            await WaitUntilAsync(() => details.AllText.Contains("Content\nfirst"));
            Assert.Contains("staged again with other content", details.AllText);
            TakePicture(window, "102-index");
            Click(window, graph.FindObject(node => node.Kind == ObjectNodeKind.Index).Center);
            await WaitUntilAsync(() => Name().StartsWith("index"));
            Click(window, graph.FindObject(node => node.Kind == ObjectNodeKind.Summary).Center);
            await WaitUntilAsync(() => graph.Content!.Objects.Edges.Count(edge => edge.Source?.Kind == ObjectNodeKind.Index) == 5);
            TakePicture(window, "103-index-expanded");
            FindBox(window, "IndexBox").IsChecked = false;
            FindBox(window, "DanglingBox").IsChecked = false;

            // Two pinned commits are compared.
            PressKey(PhysicalKey.Escape);
            PressKey(PhysicalKey.Digit0);
            Click(window, graph.FindCommit(first)!.Value);
            await WaitUntilAsync(() => details.AllText.Contains("Pin objects") && graph.HasObject(node => node.Kind == ObjectNodeKind.Tag));
            Assert.Equal(first, Assert.Single(graph.Content!.Objects.Tags).Commit.Commit.Id);
            Pin();
            await WaitUntilAsync(() => details.AllText.Contains("Unpin objects"));
            Click(window, graph.FindCommit(second)!.Value);
            await WaitUntilAsync(() => details.AllText.Contains(second.ToString()));
            Pin();
            await WaitUntilAsync(() => graph.HasObject(node => node.Use == ObjectUse.Both) && graph.HasObject(node => node.Use == ObjectUse.OnlyNewer) && graph.HasObject(node => node.Use == ObjectUse.OnlyOlder));
            TakePicture(window, "104-pinned");
            Click(window, graph.FindObject(node => node.Kind == ObjectNodeKind.Tag).Center);
            await WaitUntilAsync(() => details.AllText.Contains("tagger Ada"));

            // In the horizontal arrangement the objects are below.
            FindBox(window, "HorizontalBox").IsChecked = true;
            await WaitUntilAsync(() => graph.Content!.View.IsHorizontal);
            Assert.True(graph.FindObject(node => node.Kind == ObjectNodeKind.Tree).Top > graph.FindCommit(first)!.Value.Y + 60);
            TakePicture(window, "105-horizontal");
            PressKey(PhysicalKey.Escape);
            await WaitUntilAsync(() => Name().StartsWith("commit " + second.ToShortString()));
            await PressUntil(PhysicalKey.ArrowDown, "tree");
            await PressUntil(PhysicalKey.ArrowUp, "commit");
            FindBox(window, "HorizontalBox").IsChecked = false;

            Assert.True(FindBox(window, "AllObjectsBox").IsEnabled);
            FindBox(window, "AllObjectsBox").IsChecked = true;
            await WaitUntilAsync(() => graph.HasObject(node => node.Id == Find("HEAD:src/main.c")));
            TakePicture(window, "106-all");

            // An image does not become text, and a long text does not block the window.
            repository.GitBytes(["hash-object", "-w", "--stdin"], "\0binary");
            repository.Commit("Long", "long.txt", string.Concat(Enumerable.Range(0, 20_000).Select(i => $"Line number {i}\n")));
            await WaitUntilAsync(() => graph.HasObject(node => node.Id == Find("HEAD:long.txt")));
            var time = Stopwatch.StartNew();
            graph.FitToWindow();
            time.Restart();
            Click(window, graph.FindObject(node => node.Id == Find("HEAD:long.txt")).Center);
            await WaitUntilAsync(() => details.AllText.Contains("Only the beginning"));
            TakePicture(window, "107-long");
            output.WriteLine($"Long text after {time.ElapsedMilliseconds} ms");
            time.Restart();
            for (var i = 0; i < 10; i++) TakePicture(window, "107-long");
            output.WriteLine($"Next picture after {time.ElapsedMilliseconds / 10} ms");

            // Another repository begins without objects.
            await window.OpenAsync(repository.Root);
            Assert.False(FindBox(window, "ObjectsBox").IsChecked);
            window.Close();

            void Pin() => details.GetVisualDescendants().OfType<Button>().First(button => button.Content as string == "Pin objects")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        });
    }

    private sealed class ManualTime : TimeProvider
    {
        public TimeSpan Elapsed { get; set; } = TimeSpan.FromHours(1);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    [Fact]
    public async Task ShowsEventsWithAnimation()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        for (var i = 1; i <= 5; i++) repository.Commit($"Commit {i}");
        repository.Git("branch", "feature", "HEAD~2");
        await RunAsync(async () =>
        {
            var window = new MainWindow { Width = 1200, Height = 640 };
            window.Show();
            var graph = GetGraph(window);
            var events = window.FindControl<EventsView>("Events")!;
            var time = new ManualTime();
            graph.Time = time;
            graph.PrefersReducedMotion = () => false;
            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("5 commits, 0 unreachable"));
            Assert.Empty(events.Events);
            Assert.False(graph.IsInTransition);
            TakePicture(window, "20-no-events");

            // At the beginning everything looks as before, at the end like without an animation.
            repository.Commit("Commit 6");
            await WaitUntilAsync(() => events.Events.Length == 1);
            Assert.StartsWith("New commit", events.Events[0].Text);
            Assert.True(graph.IsInTransition);
            TakePicture(window, "21-commit-start");
            time.Elapsed += TimeSpan.FromMilliseconds(350);
            var middle = TakePicture(window, "22-commit-middle");
            time.Elapsed += TimeSpan.FromMilliseconds(350);
            TakePicture(window, "23-commit-marked");
            Assert.True(graph.IsInTransition);
            time.Elapsed += TimeSpan.FromMilliseconds(1500);
            Assert.False(graph.IsInTransition);
            Assert.NotEqual(middle, TakePicture(window, "24-commit-end"));

            // A new state ends the running animation and starts the next one from there.
            repository.Git("reset", "-q", "--hard", "HEAD~2");
            await WaitUntilAsync(() => events.Events[0].Text.Contains("2 commits became unreachable"));
            time.Elapsed += TimeSpan.FromMilliseconds(350);
            TakePicture(window, "25-reset-middle");
            repository.Git("switch", "-q", "feature");
            await WaitUntilAsync(() => events.Events[0].Text == "HEAD now points to branch feature.");
            repository.Commit("On feature", "other.txt");
            await WaitUntilAsync(() => events.Events[0].Text.Contains("Branch feature moved"));
            time.Elapsed += TimeSpan.FromMilliseconds(350);
            TakePicture(window, "26-branch-middle");

            // The unreachable commits and the branch of the event are emphasized.
            events.SelectedEvent = events.Events.Single(item => item.Text.Contains("became unreachable"));
            Assert.Equal(4, graph.HighlightCount);
            time.Elapsed += TimeSpan.FromSeconds(5);
            TakePicture(window, "27-highlight");
            repository.Git("tag", "v1");
            await WaitUntilAsync(() => events.Events[0].Text.StartsWith("Tag v1"));
            Assert.Equal(4, graph.HighlightCount);
            events.SelectedEvent = null;
            Assert.Equal(0, graph.HighlightCount);

            // The reflog explains why a commit is unreachable.
            Click(window, graph.FindCommit(graph.Content!.State.UnreachableCommits.First())!.Value);
            await WaitUntilAsync(() => GetDetails(window).AllText.Contains("reset: moving to HEAD~2"));
            Assert.Contains("Branch main moved from", GetDetails(window).AllText);
            TakePicture(window, "28-lost");

            // Many changes are only faded.
            for (var i = 0; i < 60; i++) File.WriteAllText(Path.Combine(repository.Root, ".git", "refs", "tags", $"many{i}"), graph.Content!.State.Head.Target + "\n");
            await WaitUntilAsync(() => events.Events[0].Text.Contains("tags were created"));
            TakePicture(window, "29-many");

            FindBox(window, "HorizontalBox").IsChecked = true;
            await WaitUntilAsync(() => graph.Content!.View.IsHorizontal);
            Assert.False(graph.IsInTransition);
            FindBox(window, "TagsBox").IsChecked = false;
            repository.Commit("Horizontal", "other.txt");
            await WaitUntilAsync(() => events.Events[0].Text.StartsWith("New commit"));
            time.Elapsed += TimeSpan.FromMilliseconds(350);
            TakePicture(window, "30-horizontal-middle");

            window.FindControl<ComboBox>("AnimationBox")!.SelectedItem = AnimationSpeed.Off;
            repository.Commit("Without animation", "other.txt");
            await WaitUntilAsync(() => GetStatus(window).Contains("9 commits"));
            Assert.False(graph.IsInTransition);
            window.FindControl<ComboBox>("AnimationBox")!.SelectedItem = AnimationSpeed.Fast;
            graph.PrefersReducedMotion = () => true;
            repository.Commit("Reduced motion", "other.txt");
            await WaitUntilAsync(() => GetStatus(window).Contains("10 commits"));
            Assert.False(graph.IsInTransition);

            FindBox(window, "EventsBox").IsChecked = false;
            Assert.False(events.IsVisible);
            // Opening a repository removes the events, even if it is the same one.
            await window.OpenAsync(repository.Root);
            Assert.Empty(events.Events);
            window.Close();
        });
    }

    [Fact]
    public async Task ShowsIndexAndLastCommit()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        var bare = repository.At(Path.Combine(repository.BaseDirectory, "bare.git"));
        await RunAsync(async () =>
        {
            var window = new MainWindow { Width = 1000, Height = 700 };
            window.Show();
            var view = window.FindControl<IndexView>("Files")!;
            view.PrefersReducedMotion = () => false;
            string[] Index() => [.. view.IndexList.Rows.Select(row => row.IsTitle ? $"[{row.Text}]" : $"{row.Status} {row.Text} {row.Note}".Trim())];
            string[] Commit() => [.. view.CommitList.Rows.Select(row => $"{row.Text} {row.Note}".Trim())];
            void PressKey(PhysicalKey key) => window.KeyPressQwerty(key, RawInputModifiers.None);

            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => view.AllText.Contains("Nothing staged"));
            Assert.Contains("New and changed files appear here only after git add.", view.AllText);
            GetGraph(window).PrefersReducedMotion = () => false;
            Assert.Contains("No commits yet", view.AllText);
            TakePicture(window, "50-nothing-staged");

            repository.Write("main.c", "1\n");
            repository.Write("notes.txt", "1\n");
            repository.Git("add", ".");
            await WaitUntilAsync(() => Index().Length == 2);
            Assert.Equal(["Added main.c", "Added notes.txt"], Index());
            Assert.DoesNotContain("Nothing staged", view.AllText);
            Assert.True(view.IndexList.IsMarking);
            Assert.False(GetGraph(window).IsInTransition);
            TakePicture(window, "51-staged");
            repository.Git("commit", "-q", "-m", "First");
            await WaitUntilAsync(() => Commit().Length == 2);
            Assert.Equal(["[Nothing staged]"], Index());
            Assert.All(view.CommitList.Rows, row => Assert.True(row.IsMarked));
            Assert.Contains("First  (2 files)", view.AllText);
            TakePicture(window, "52-committed");

            // Only the changed file is emphasized, and not for long.
            repository.Write("main.c", "2\n");
            repository.Git("mv", "notes.txt", "docs.txt");
            repository.Git("commit", "-q", "-a", "-m", "Second");
            await WaitUntilAsync(() => Commit().Contains("docs.txt"));
            await WaitUntilAsync(() => !view.CommitList.IsMarking);
            repository.Write("main.c", "3\n");
            repository.Git("add", ".");
            await WaitUntilAsync(() => Index().FirstOrDefault() == "Modified main.c");
            view.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            await WaitUntilAsync(() => Index().Length == 3);
            Assert.Equal(["Modified main.c", "[Same content as in the last commit]", "docs.txt"], Index());
            repository.Git("commit", "-q", "-m", "Third");
            await WaitUntilAsync(() => Index().FirstOrDefault() == "[Nothing staged]");
            Assert.Equal(["main.c"], view.CommitList.Rows.Where(row => row.IsMarked).Select(row => row.Text));

            repository.Git("switch", "-q", "-c", "other");
            repository.Commit("On other", "main.c");
            repository.Git("switch", "-q", "main");
            repository.Commit("On main", "main.c");
            repository.GitMayFail("merge", "-q", "other");
            await WaitUntilAsync(() => Index().FirstOrDefault() == "Conflicted main.c");
            TakePicture(window, "53-conflict");
            repository.Git("merge", "--abort");

            // Many files are grouped by folders.
            for (var i = 0; i < 250; i++) repository.Write($"src/part{i % 3}/file{i:000}.c", $"{i}\n");
            repository.Git("add", ".");
            await WaitUntilAsync(() => Index().FirstOrDefault() == "src/ 250 added");
            repository.Git("commit", "-q", "-m", "Many files");
            await WaitUntilAsync(() => Commit().FirstOrDefault() == "src/ 250 files");
            Assert.Equal(["src/ 250 files", "docs.txt", "main.c"], Commit());
            Assert.Equal(["[Nothing staged]", "[Same content as in the last commit]", "src/ 250 files", "docs.txt", "main.c"], Index());
            var list = view.CommitList.GetVisualDescendants().OfType<ListBox>().Single();
            TakePicture(window, "54-folders");
            var folder = list.ContainerFromIndex(0)!;
            var position = folder.TranslatePoint(new Point(30, folder.Bounds.Height / 2), window)!.Value;
            window.MouseDown(position, MouseButton.Left);
            window.MouseUp(position, MouseButton.Left);
            Assert.Equal(["src/ 250 files", "part0/ 84 files", "part1/ 83 files", "part2/ 83 files", "docs.txt", "main.c"], Commit());
            TakePicture(window, "55-expanded");
            // The same with the keyboard.
            PressKey(PhysicalKey.ArrowDown);
            PressKey(PhysicalKey.Enter);
            Assert.Equal(6 + 84, Commit().Length);
            TakePicture(window, "56-expanded-with-keyboard");
            PressKey(PhysicalKey.Enter);
            Assert.Equal(6, Commit().Length);

            // A single change stays visible although the files are grouped, and the folders stay expanded.
            repository.Write("src/part1/file001.c", "changed\n");
            repository.Git("add", ".");
            await WaitUntilAsync(() => Index()[0] == "Modified src/part1/file001.c");
            repository.Git("commit", "-q", "-m", "One file");
            await WaitUntilAsync(() => view.AllText.Contains("One file"));
            Assert.Equal(["src/", "part1/"], view.CommitList.Rows.Where(row => row.IsMarked).Select(row => row.Text));
            TakePicture(window, "57-marked-folders");

            repository.Git("update-index", "--split-index");
            await WaitUntilAsync(() => view.AllText.Contains("The index cannot be displayed. A split index is not supported."));
            Assert.Equal(6, Commit().Length);
            repository.Git("update-index", "--no-split-index");
            await WaitUntilAsync(() => view.AllText.Contains("Nothing staged"));

            // The splitter between two panels must work in every combination of visible panels.
            var grid = window.FindControl<Grid>("ContentGrid")!;
            var events = window.FindControl<EventsView>("Events")!;
            var graph = GetGraph(window);
            Drag("FilesSplitter", -60);
            var (graphHeight, eventsHeight) = (graph.Bounds.Height, events.Bounds.Height);
            FindBox(window, "FilesBox").IsChecked = false;
            window.UpdateLayout();
            Assert.False(view.IsVisible);
            Drag("EventsSplitter", -50);
            TakePicture(window, "58-without-index");
            FindBox(window, "EventsBox").IsChecked = false;
            window.UpdateLayout();
            Assert.Equal(grid.Bounds.Height, graph.Bounds.Height);
            FindBox(window, "EventsBox").IsChecked = true;
            FindBox(window, "FilesBox").IsChecked = true;
            window.UpdateLayout();
            Assert.True(events.Bounds.Height > eventsHeight && graph.Bounds.Height < graphHeight);
            Assert.Equal(grid.Bounds.Height, view.Bounds.Height + events.Bounds.Height + graph.Bounds.Height + 10, 3.0);

            // At the smallest size everything keeps its share.
            (window.Width, window.Height) = (640, 400);
            TakePicture(window, "59-small");
            Assert.True(graph.Bounds.Height > 80 && events.Bounds.Height > 20);

            repository.Git("clone", "-q", "--bare", repository.Root, bare.Root);
            await window.OpenAsync(bare.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("unreachable"));
            Assert.False(view.IsVisible);
            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => view.IsVisible && Commit().Length == 3);
            Assert.False(view.CommitList.IsMarking);
            window.Close();

            void Drag(string name, double distance)
            {
                var splitter = window.FindControl<GridSplitter>(name)!;
                var start = splitter.TranslatePoint(new Point(200, 2), window)!.Value;
                var before = graph.Bounds.Height;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(start + new Vector(0, distance));
                window.MouseUp(start + new Vector(0, distance), MouseButton.Left);
                window.UpdateLayout();
                Assert.Equal(before + distance, graph.Bounds.Height, 2.0);
            }
        });
    }

    [Fact]
    public async Task SwitchesBetweenRepositoriesAndKeepsSettings()
    {
        using var first = TestRepository.Create(GitExecutable.All[0]);
        first.Commit("In the first");
        var second = first.At(Path.Combine(first.BaseDirectory, "second"));
        first.Git("clone", "-q", first.Root, second.Root);
        second.Commit("In the second");
        var store = new SettingsStore(Path.Combine(first.BaseDirectory, ".gitvisualizer"));

        await RunAsync(async () =>
        {
            var window = new MainWindow(store) { Width = 1000, Height = 500 };
            window.Show();
            await window.OpenAsync(first.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("1 commit, 0"));
            FindBox(window, "TagsBox").IsChecked = false;
            await window.OpenAsync(second.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("2 commits, 0"));

            // Changes of the first repository have no effect any more.
            first.Commit("Not displayed");
            first.Commit("Not displayed either");
            second.Commit("Displayed");
            await WaitUntilAsync(() => GetStatus(window).Contains("3 commits, 0"));
            Assert.Contains(GetGraph(window).Content!.State.Commits.Values, commit => commit.Subject == "Displayed");

            // The current repository stays open if another one cannot be opened.
            var pathBox = window.FindControl<TextBox>("PathBox")!;
            pathBox.Text = Path.Combine(first.BaseDirectory, "missing");
            pathBox.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await WaitUntilAsync(() => GetNotice(window).Contains("does not exist"));
            pathBox.Text = second.Root;
            Assert.Contains("3 commits", GetStatus(window));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await WaitUntilAsync(() => GetNotice(window).Length == 0 && GetStatus(window).Contains("3 commits, 0"));

            // The latest request wins even if the others take longer.
            await Task.WhenAll(window.OpenAsync(second.Root), window.OpenAsync(first.Root), window.OpenAsync(second.Root), window.OpenAsync(first.Root));
            await WaitUntilAsync(() => GetStatus(window).Contains("3 commits, 0"));
            Assert.Contains(GetGraph(window).Content!.State.Commits.Values, commit => commit.Subject == "Not displayed");

            Directory.Move(second.Root, second.Root + "-moved");
            var button = window.FindControl<Button>("RecentButton")!;
            button.Flyout!.ShowAt(button);
            var panel = window.FindControl<StackPanel>("RecentPanel")!;
            await WaitUntilAsync(() => panel.Children.Count == 2 && panel.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "not found" && text.IsVisible));
            TakePicture(window, "16-recent");
            window.Close();
        });

        var settings = store.Load();
        Assert.Equal([first.Root, second.Root], settings.RecentRepositories);
        Assert.Equal([Core.RefKind.Tag], settings.View.HiddenRefs);
    }

    [Fact]
    public async Task EmptyDeletedAndDamagedRepositories()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        await RunAsync(async () =>
        {
            var window = new MainWindow { Width = 1000, Height = 400 };
            window.Show();
            await window.OpenAsync(repository.Root);
            await WaitUntilAsync(() => GetStatus(window).Contains("No commits yet"));
            Click(window, GetGraph(window).FindLabel(new HeadSelection(null))!.Value.Center);
            await WaitUntilAsync(() => GetDetails(window).AllText.Contains("does not exist yet"));
            TakePicture(window, "17-empty");

            for (var i = 0; i < 3; i++) repository.Commit($"Commit {i}");
            await WaitUntilAsync(() => GetStatus(window).Contains("3 commits, 0"));
            var middle = repository.Git("rev-parse", "HEAD~1");
            var file = new FileInfo(Path.Combine(repository.Root, ".git", "objects", middle[..2], middle[2..])) { IsReadOnly = false };
            file.Delete();
            await WaitUntilAsync(() => GetGraph(window).Content!.State.MissingCommits.Count == 1);
            Click(window, GetGraph(window).FindCommit(Core.ObjectId.Parse(repository.Git("rev-parse", "HEAD")))!.Value);
            await WaitUntilAsync(() => GetDetails(window).AllText.Contains("because the parent is missing"));
            TakePicture(window, "18-missing");

            var git = Path.Combine(repository.Root, ".git");
            foreach (var item in new DirectoryInfo(git).EnumerateFiles("*", SearchOption.AllDirectories)) item.IsReadOnly = false;
            Directory.Delete(git, recursive: true);
            await WaitUntilAsync(() => GetNotice(window).Contains("no longer exists"));
            Assert.NotEmpty(GetGraph(window).Content!.History.Nodes);
            window.Close();
        });
    }

    /// <summary>Reference repository of the specification: 1,000 commits, 50 refs and 1,000 files.</summary>
    private static TestRepository CreateReferenceRepository(bool asSingleFiles)
    {
        var repository = TestRepository.Create(GitExecutable.All[0]);
        var random = new Random(7);
        var script = new StringBuilder();
        for (var i = 1; i <= 1000; i++)
        {
            script.Append($"commit refs/heads/{(i % 23 < 18 || i < 50 ? "main" : $"branch{i / 23}")}\nmark :{i}\n");
            script.Append($"committer Ada <ada@example.com> {1_700_000_000 + i * 60} +0100\ndata <<END\nCommit number {i}\nEND\n");
            if (i >= 50 && i % 23 == 18) script.Append($"from :{i - 1}\n");
            if (i >= 73 && i % 23 == 0) script.Append($"from :{i - 6}\nmerge :{i - 1}\n");
            var files = i == 1 ? Enumerable.Range(0, 1000) : Enumerable.Range(0, 3).Select(_ => random.Next(1000));
            foreach (var file in files) script.Append($"M 100644 inline dir{file % 40}/file{file}.txt\ndata <<END\nContent {file} {i}\nEND\n");
            script.Append('\n');
        }
        repository.GitBytes(["-c", $"fastimport.unpackLimit={(asSingleFiles ? 100_000 : 1)}", "fast-import", "--quiet", "--force"], script.ToString());
        repository.Git("reset", "-q", "--hard");
        for (var i = 0; i < 10; i++) repository.Git("tag", $"tag{i}", $"HEAD~{i * 20}");
        if (asSingleFiles)
        {
            // So many single files only exist if the commits were created here one after the other. Git then also writes a reflog.
            var ids = repository.Git("rev-list", "--all", "--reverse").Split('\n');
            File.WriteAllLines(Path.Combine(repository.Root, ".git", "logs", "HEAD"),
                ids.Select((id, i) => $"{(i == 0 ? new string('0', 40) : ids[i - 1])} {id} Ada <ada@example.com> {1_700_000_000 + i * 60} +0100\tcommit: Commit"));
        }
        return repository;
    }

    [Fact]
    public async Task MeetsPerformanceTargets()
    {
        using var packed = CreateReferenceRepository(asSingleFiles: false);
        await Measure(packed, "packed");
        // Many single files are the slowest case for reading.
        using var loose = CreateReferenceRepository(asSingleFiles: true);
        await Measure(loose, "single files");

        async Task Measure(TestRepository repository, string name)
        {
            var reader = GitRepositoryReader.Open(repository.Root);
            // Nobody has opened the files before, so this includes the delay caused by virus scanners.
            var time = Stopwatch.StartNew();
            var history = HistoryLayout.Create(reader.ReadReachableState());
            var reachable = time.ElapsedMilliseconds;
            Assert.Equal(1000, history.Nodes.Length);
            time.Restart();
            var state = reader.ReadState();
            var first = time.ElapsedMilliseconds;
            time.Restart();
            reader.ReadState();
            output.WriteLine($"{name}: {state.Commits.Count} commits, {state.ObjectCount} objects, {state.Refs.Length} refs, {state.Index!.Value.Length} files, " +
                $"reachable commits {reachable} ms, all objects {first} ms, next read {time.ElapsedMilliseconds} ms");

            await Session.Value.Dispatch(async () =>
            {
                var window = new MainWindow { Width = 1400, Height = 900 };
                window.Show();
                time.Restart();
                await window.OpenAsync(repository.Root);
                // Reachable commits appear first, only they have to meet the target.
                await WaitUntilAsync(() => GetGraph(window).Content is not null);
                TakePicture(window, "6-reference");
                var opened = time.ElapsedMilliseconds;
                await WaitUntilAsync(() => GetStatus(window).Contains("1000 commits, 0 unreachable"));
                output.WriteLine($"{name}: complete after {time.ElapsedMilliseconds} ms");
                var graph = window.GetVisualDescendants().OfType<GraphView>().Single();
                window.FindControl<CheckBox>("ObjectsBox")!.IsChecked = true;
                await WaitUntilAsync(() => graph.HasObject(node => node.Kind == Core.ObjectNodeKind.Tree));

                // Only the animation of a commit in a large graph has to be calculated completely for every frame.
                var clock = new ManualTime();
                graph.Time = clock;
                graph.PrefersReducedMotion = () => false;
                repository.Commit("One more", "dir0/one-more.txt");
                await WaitUntilAsync(() => graph.IsInTransition);
                // While an animation is running, several frames are drawn for each picture.
                var count = graph.RenderCount;
                var animated = MeasureFrames(() => clock.Elapsed += TimeSpan.FromMilliseconds(15)) * 40 / (graph.RenderCount - count);
                Assert.True(graph.RenderCount - count >= 40);
                clock.Elapsed += TimeSpan.FromSeconds(5);
                output.WriteLine($"{name}: frame {animated:F1} ms during animation");
                Assert.True(animated < 33, "Less than 30 frames per second.");

                var normal = MeasureFrames(() => graph.Pan(new Vector(0, -25)));
                graph.FitToWindow();
                var overview = MeasureFrames(() => graph.Zoom(1.01, new Point(300, 300)));
                TakePicture(window, "7-reference-overview");
                output.WriteLine($"{name}: opened after {opened} ms, frame {normal:F1} ms at 100 %, {overview:F1} ms in overview");
                Assert.True(opened < 2000 && reachable < 2000, $"Opening took {opened} ms, reading the reachable commits {reachable} ms.");
                Assert.True(normal < 33 && overview < 33, "Less than 30 frames per second.");
                window.Close();
                return true; // With a result, the dispatcher waits for the end of the task.

                double MeasureFrames(Action change)
                {
                    time.Restart();
                    for (var i = 0; i < 40; i++)
                    {
                        change();
                        Dispatcher.UIThread.RunJobs();
                        window.CaptureRenderedFrame()?.Dispose();
                    }
                    return time.Elapsed.TotalMilliseconds / 40;
                }
            }, CancellationToken.None);
        }
    }
}
