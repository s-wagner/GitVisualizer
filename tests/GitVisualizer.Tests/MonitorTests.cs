using System.Collections.Concurrent;
using System.Diagnostics;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.Tests;

[Collection(nameof(TimingCollection))]
public class MonitorTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static TheoryData<GitExecutable, string> RefFormats
    {
        get
        {
            var data = new TheoryData<GitExecutable, string>();
            foreach (var git in GitExecutable.All)
            {
                data.Add(git, "files");
                if (git.SupportsReftable) data.Add(git, "reftable");
            }
            return data;
        }
    }

    /// <summary>Collects everything a monitor reports.</summary>
    private sealed class Recorder : IAsyncDisposable
    {
        private readonly RepositoryMonitor _monitor;
        private readonly BlockingCollection<RepositoryState> _states = [];

        public Recorder(string path, MonitorOptions? options = null)
        {
            _monitor = new RepositoryMonitor(GitRepositoryReader.Open(path), options);
            _monitor.StateChanged += _states.Add;
            _monitor.Failed += Failures.Enqueue;
            _monitor.Start();
            WaitFor(_ => true);
        }

        public ConcurrentQueue<RepositoryException> Failures { get; } = [];

        public int StateCount { get; private set; }

        public bool ReceivesEvents => _monitor.ReceivesEvents;

        public RepositoryState WaitFor(Func<RepositoryState, bool> condition)
        {
            var time = Stopwatch.StartNew();
            while (_states.TryTake(out var state, Math.Max(0, (int)(Timeout - time.Elapsed).TotalMilliseconds)))
            {
                StateCount++;
                if (condition(state)) return state;
            }
            throw new TimeoutException($"The expected state was not reported. Failures: {string.Join(", ", Failures.Select(e => e.Message))}");
        }

        public ValueTask DisposeAsync() => _monitor.DisposeAsync();
    }

    private static void WaitUntil(Func<bool> condition)
    {
        Assert.True(SpinWait.SpinUntil(condition, Timeout));
    }

    [Theory, MemberData(nameof(RefFormats))]
    public async Task ReportsEveryKindOfChange(GitExecutable git, string refFormat)
    {
        using var repository = TestRepository.Create(git, refFormat: refFormat);
        await using var recorder = new Recorder(repository.Root);
        Assert.True(recorder.ReceivesEvents);

        Measure("add", () => { repository.Write("a.txt", "1\n"); repository.Git("add", "a.txt"); }, state => state.Index!.Value.Length == 1);
        Measure("commit", () => repository.Git("commit", "-q", "-m", "One"), state => state.Head.Target is not null);
        Measure("branch", () => repository.Git("branch", "feature"), state => state.Refs.Length == 2);
        Measure("switch", () => repository.Git("switch", "-q", "feature"), state => state.Head.Branch == "refs/heads/feature");
        Measure("amend", () => repository.Git("commit", "-q", "--amend", "-m", "Better"), state => state.Commits.Count == 2);
        Measure("detach", () => repository.Git("switch", "-q", "--detach"), state => state.Head.IsDetached);
        Measure("delete", () => repository.Git("branch", "-D", "feature"), state => state.Refs.Length == 1);
        Assert.Empty(recorder.Failures);

        void Measure(string name, Action action, Func<RepositoryState, bool> condition)
        {
            action();
            var time = Stopwatch.StartNew();
            recorder.WaitFor(condition);
            output.WriteLine($"{name}: {time.ElapsedMilliseconds} ms after the command");
        }
    }

    [Fact]
    public async Task ChecksRegularlyWithoutEvents()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        await using var recorder = new Recorder(repository.Root,
            new MonitorOptions { UseFileSystemEvents = false, PollInterval = TimeSpan.FromMilliseconds(100) });
        Assert.False(recorder.ReceivesEvents);
        repository.Commit("One");
        recorder.WaitFor(state => state.Commits.Count == 1);
    }

    [Fact]
    public async Task UnchangedStateIsNotReported()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Commit("One");
        await using var recorder = new Recorder(repository.Root);
        repository.Write(".git/unrelated.txt", "x");
        repository.Git("gc", "-q");
        Thread.Sleep(1500);
        repository.Commit("Two");
        Assert.Equal(2, recorder.WaitFor(state => state.Commits.Count == 2 && state.Head.Target is not null).Commits.Count);
        Assert.Empty(recorder.Failures);
    }

    [Theory, MemberData(nameof(RefFormats))]
    public async Task GitWorksWhileReading(GitExecutable git, string refFormat)
    {
        using var repository = TestRepository.Create(git, refFormat: refFormat);
        repository.Commit("Initial");
        using var stop = new CancellationTokenSource();
        var reads = 0;
        var prunedParents = 0;
        var failures = new ConcurrentBag<string>();
        var inconsistencies = new ConcurrentBag<string>();
        // Reads without any pause, which is much more than the monitor does.
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            var reader = GitRepositoryReader.Open(repository.Root);
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var state = reader.ReadState();
                    Interlocked.Increment(ref reads);
                    foreach (var problem in state.Problems) inconsistencies.Add(problem);
                    // Git removes unreachable commits one by one, so their parents can already be gone.
                    if (state.MissingCommits.Count > 0) Interlocked.Increment(ref prunedParents);
                    var reachable = state.Commits.Values.Where(commit => !state.UnreachableCommits.Contains(commit.Id));
                    if (reachable.SelectMany(commit => commit.Parents).Any(state.MissingCommits.Contains)) inconsistencies.Add("missing parents of reachable commits");
                    if (state.Head.Target is { } head && !state.Commits.ContainsKey(head)) inconsistencies.Add("missing HEAD");
                }
                catch (RepositoryException e)
                {
                    failures.Add(e.Message);
                }
            }
        })).ToArray();

        try
        {
            for (var i = 0; i < 12; i++)
            {
                repository.Commit($"Commit {i}");
                repository.Git("switch", "-q", "-c", $"branch{i}", "HEAD~1");
                repository.Commit($"Branch {i}", "other.txt");
                repository.Git("switch", "-q", "main");
                repository.Git("merge", "-q", "-m", "Merge", $"branch{i}");
                repository.Git("branch", "-D", $"branch{i}");
                if (i % 3 == 0) repository.Git("gc", "-q");
                if (i % 4 == 0) repository.Git("reset", "-q", "--hard", "HEAD~1");
                if (i == 8)
                {
                    repository.Git("reflog", "expire", "--expire=now", "--all");
                    repository.Git("gc", "-q", "--prune=now");
                }
            }
        }
        finally
        {
            stop.Cancel();
            await Task.WhenAll(readers);
        }
        output.WriteLine($"{reads} reads, {failures.Count} failed reads, {prunedParents} with pruned parents, {inconsistencies.Count} inconsistencies");
        foreach (var text in failures.Concat(inconsistencies).GroupBy(text => text).Select(group => $"{group.Count()} x {group.Key}").Take(20)) output.WriteLine(text);
        GitComparison.AssertMatchesGit(repository);
        Assert.Empty(Directory.GetFiles(repository.Root, "tmp_*", SearchOption.AllDirectories));
        Assert.Empty(inconsistencies);
        // Without pauses a read can be overtaken by new changes again and again. The monitor then simply repeats it.
        Assert.All(failures, message => Assert.Contains("too fast", message));
        Assert.True(failures.Count <= reads / 100);
        Assert.True(reads > 20);
    }

    [Fact]
    public async Task RepositoryCanBeDeletedAndRestored()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Commit("One");
        await using var recorder = new Recorder(repository.Root, new MonitorOptions { MaxRetryDelay = TimeSpan.FromSeconds(1) });
        var git = Path.Combine(repository.Root, ".git");
        foreach (var file in new DirectoryInfo(git).EnumerateFiles("*", SearchOption.AllDirectories)) file.IsReadOnly = false;
        Directory.Delete(git, recursive: true);
        WaitUntil(() => recorder.Failures.Any(e => e is RepositoryGoneException));

        repository.Git("init", "-q", "-b", "main");
        recorder.WaitFor(state => state.Commits.IsEmpty);
        repository.Commit("New");
        recorder.WaitFor(state => state.Commits.Count == 1);
    }

    [Fact]
    public async Task RepositoryCanBeMoved()
    {
        // Windows does not allow to move a directory while a directory inside of it is watched.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows refuses to move a watched repository.");
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Commit("One");
        await using var recorder = new Recorder(repository.Root, new MonitorOptions { PollInterval = TimeSpan.FromMilliseconds(500) });
        Directory.Move(repository.Root, repository.Root + "-moved");
        WaitUntil(() => recorder.Failures.Any(e => e is RepositoryGoneException));
    }
}
