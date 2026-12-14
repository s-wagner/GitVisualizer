using System.Diagnostics;
using System.Threading.Channels;
using GitVisualizer.Core;

namespace GitVisualizer.Git;

public sealed record MonitorOptions
{
    /// <summary>The state is read after the file system was quiet for this time.</summary>
    public TimeSpan QuietTime { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>The state is read after this time even if the file system is not quiet.</summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Interval of the check that compensates lost file system events.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Delay after the first failure, doubled with every further one up to the maximum.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(10);

    public bool UseFileSystemEvents { get; init; } = true;
}

/// <summary>
/// Reads the state of a repository whenever it changes. File system events are only a trigger,
/// the state is never derived from them.
/// </summary>
public sealed class RepositoryMonitor : IAsyncDisposable
{
    private readonly IRepositoryReader _reader;
    private readonly MonitorOptions _options;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private volatile bool _watchersFailed;
    private Task _loop = Task.CompletedTask;

    // Holds at most one pending request to read the state.
    private readonly Channel<bool> _requests =
        Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public RepositoryMonitor(IRepositoryReader reader, MonitorOptions? options = null)
    {
        _reader = reader;
        _options = options ?? new MonitorOptions();
    }

    /// <summary>Raised on a background thread for the first and every changed state.</summary>
    public event Action<RepositoryState>? StateChanged;

    /// <summary>Raised on a background thread. The last state remains valid and reading is repeated.</summary>
    public event Action<RepositoryException>? Failed;

    /// <summary>Raised on a background thread when reading works again after a failure.</summary>
    public event Action? Recovered;

    /// <summary>False if changes are only found by checking regularly, e.g. on network drives.</summary>
    public bool ReceivesEvents => _watchers.Count > 0 && !_watchersFailed;

    public void Start() => _loop = Task.Run(RunAsync);

    /// <summary>Requests to read the state as soon as possible.</summary>
    public void Refresh() => _requests.Writer.TryWrite(true);

    public async ValueTask DisposeAsync()
    {
        await _cancellation.CancelAsync();
        await _loop;
        DisposeWatchers();
        _cancellation.Dispose();
    }

    private async Task RunAsync()
    {
        RepositoryState? last = null;
        var failures = 0;
        try
        {
            while (true)
            {
                // Watching starts before reading, so no change can be missed in between.
                EnsureWatchers();
                try
                {
                    // The first result appears quickly, unreachable commits follow.
                    if (last is null)
                    {
                        last = _reader.ReadReachableState(_cancellation.Token);
                        StateChanged?.Invoke(last);
                    }
                    var state = _reader.ReadState(_cancellation.Token);
                    if (failures > 0) Recovered?.Invoke();
                    failures = 0;
                    if (!state.HasSameContentAs(last)) StateChanged?.Invoke(last = state);
                }
                catch (RepositoryException e)
                {
                    failures++;
                    Failed?.Invoke(e);
                }
                if (await WaitForRequestAsync(failures == 0 ? _options.PollInterval : GetRetryDelay(failures)))
                    await WaitUntilQuietAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // The monitor was disposed.
        }
    }

    private TimeSpan GetRetryDelay(int failures)
    {
        var delay = _options.RetryDelay * Math.Pow(2, Math.Min(failures - 1, 16));
        return delay < _options.MaxRetryDelay ? delay : _options.MaxRetryDelay;
    }

    /// <returns>False if the time has elapsed without a request.</returns>
    private async Task<bool> WaitForRequestAsync(TimeSpan timeout)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(_cancellation.Token);
        timer.CancelAfter(timeout);
        try
        {
            return await _requests.Reader.ReadAsync(timer.Token);
        }
        catch (OperationCanceledException) when (!_cancellation.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task WaitUntilQuietAsync()
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            var remaining = _options.MaxDelay - Stopwatch.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero) return;
            if (!await WaitForRequestAsync(remaining < _options.QuietTime ? remaining : _options.QuietTime)) return;
        }
    }

    private void EnsureWatchers()
    {
        if (!_options.UseFileSystemEvents || ReceivesEvents) return;
        DisposeWatchers();
        try
        {
            foreach (var directory in _reader.WatchedDirectories) _watchers.Add(CreateWatcher(directory));
            _watchersFailed = false;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Regular checks replace the events until the next attempt.
            DisposeWatchers();
        }
    }

    private FileSystemWatcher CreateWatcher(string directory)
    {
        var watcher = new FileSystemWatcher(directory)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        watcher.Created += OnChanged;
        watcher.Changed += OnChanged;
        watcher.Deleted += OnChanged;
        watcher.Renamed += OnChanged;
        watcher.Error += (_, _) =>
        {
            _watchersFailed = true;
            Refresh();
        };
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        // Git writes to a lock file first and then renames it, which causes another event.
        if (e.Name?.EndsWith(".lock", StringComparison.Ordinal) != true) Refresh();
    }

    private void DisposeWatchers()
    {
        foreach (var watcher in _watchers) watcher.Dispose();
        _watchers.Clear();
    }
}
