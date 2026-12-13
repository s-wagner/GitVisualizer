using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitVisualizer.App;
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
            await window.OpenAsync(repository.BaseDirectory);
            Assert.Contains("not inside a Git repository", GetStatus(window));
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
            var position = graph.TranslatePoint(tree.Center, window)!.Value;
            window.MouseDown(position, MouseButton.Left);
            window.MouseUp(position, MouseButton.Left);
            await WaitUntilAsync(() => graph.HasObject(node => node is { Kind: Core.ObjectNodeKind.Tree, Column: 2 }));
            TakePicture(window, "4-expanded");
            var inner = graph.TranslatePoint(graph.FindObject(node => node is { Kind: Core.ObjectNodeKind.Tree, Column: 2 }).Center, window)!.Value;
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
            var time = Stopwatch.StartNew();
            var state = reader.ReadState();
            var first = time.ElapsedMilliseconds;
            time.Restart();
            reader.ReadState();
            output.WriteLine($"{name}: {state.Commits.Count} commits, {state.ObjectCount} objects, {state.Refs.Length} refs, {state.Index!.Value.Length} files, " +
                $"first read {first} ms, next read {time.ElapsedMilliseconds} ms");

            await Session.Value.Dispatch(async () =>
            {
                var window = new MainWindow { Width = 1400, Height = 900 };
                window.Show();
                time.Restart();
                await window.OpenAsync(repository.Root);
                await WaitUntilAsync(() => GetStatus(window).Contains("1000 commits"));
                TakePicture(window, "6-reference");
                var opened = time.ElapsedMilliseconds;
                var graph = window.GetVisualDescendants().OfType<GraphView>().Single();
                window.FindControl<CheckBox>("ObjectsBox")!.IsChecked = true;
                await WaitUntilAsync(() => graph.HasObject(node => node.Kind == Core.ObjectNodeKind.Tree));

                var normal = MeasureFrames(() => graph.Pan(new Vector(0, -25)));
                graph.FitToWindow();
                var overview = MeasureFrames(() => graph.Zoom(1.01, new Point(300, 300)));
                TakePicture(window, "7-reference-overview");
                output.WriteLine($"{name}: opened after {opened} ms, frame {normal:F1} ms at 100 %, {overview:F1} ms in overview");
                Assert.True(opened < 2000, $"Opening took {opened} ms.");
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
