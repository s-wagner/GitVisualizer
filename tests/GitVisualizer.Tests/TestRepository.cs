using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace GitVisualizer.Tests;

/// <summary>Git executable used to create repositories and to compare results.</summary>
public sealed record GitExecutable(string Path, Version Version)
{
    /// <summary>
    /// The variable GITVISUALIZER_TEST_GIT contains the executables to test with, separated like PATH.
    /// Without it, the git command found in PATH is used.
    /// </summary>
    public static readonly GitExecutable[] All =
        (Environment.GetEnvironmentVariable("GITVISUALIZER_TEST_GIT") ?? "git")
            .Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(Create).ToArray();

    public bool SupportsReftable => Version >= new Version(2, 45);

    private static GitExecutable Create(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path, "--version") { RedirectStandardOutput = true })!;
        var parts = process.StandardOutput.ReadToEnd().Trim().Split(' ')[2].Split('.');
        return new GitExecutable(path, new Version(int.Parse(parts[0]), int.Parse(parts[1])));
    }

    public override string ToString() => $"git {Version}";
}

/// <summary>Temporary repository that is independent of the Git configuration of the user.</summary>
public sealed class TestRepository : IDisposable
{
    private readonly GitExecutable _git;
    private readonly bool _ownsBase;
    private long _time = 1_700_000_000;

    private TestRepository(GitExecutable git, string directory, string baseDirectory, bool ownsBase)
    {
        _git = git;
        _ownsBase = ownsBase;
        Root = directory;
        BaseDirectory = baseDirectory;
    }

    public string Root { get; }

    /// <summary>Temporary directory that contains the repository and can hold others.</summary>
    public string BaseDirectory { get; }

    public static TestRepository Create(GitExecutable git, string objectFormat = "sha1", string refFormat = "files", bool bare = false)
    {
        var baseDirectory = Path.Combine(Path.GetTempPath(), "gitvisualizer-tests", Guid.NewGuid().ToString("N"));
        var root = Path.Combine(baseDirectory, "repo");
        Directory.CreateDirectory(root);
        var repository = new TestRepository(git, root, baseDirectory, ownsBase: true);
        List<string> arguments = ["init", "-q", "-b", "main", $"--object-format={objectFormat}"];
        if (refFormat != "files") arguments.Add($"--ref-format={refFormat}");
        if (bare) arguments.Add("--bare");
        repository.Git([.. arguments]);
        return repository;
    }

    /// <summary>Another repository inside of the same temporary directory.</summary>
    public TestRepository At(string directory) => new(_git, directory, BaseDirectory, ownsBase: false);

    public string Git(params string[] arguments) => Encoding.UTF8.GetString(Run(arguments, null, check: true).Output).TrimEnd('\n');

    /// <summary>For commands that are expected to fail, e.g. a merge with conflicts.</summary>
    public void GitMayFail(params string[] arguments) => Run(arguments, null, check: false);

    public (int ExitCode, string Error) TryGit(params string[] arguments)
    {
        var (exitCode, _, error) = Run(arguments, null, check: false);
        return (exitCode, error);
    }

    public byte[] GitBytes(string[] arguments, string? input = null) => Run(arguments, input, check: true).Output;

    private (int ExitCode, byte[] Output, string Error) Run(string[] arguments, string? input, bool check)
    {
        var start = new ProcessStartInfo(_git.Path)
        {
            WorkingDirectory = Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        string[] settings = ["core.autocrlf=false", "commit.gpgsign=false", "protocol.file.allow=always", "gc.auto=0", "advice.detachedHead=false"];
        foreach (var setting in settings)
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(setting);
        }
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("GIT_", StringComparison.Ordinal)).ToList())
            start.Environment.Remove(name);
        // Every command is one minute later than the previous one, so the hashes are reproducible.
        var time = (_time += 60).ToString(CultureInfo.InvariantCulture) + " +0100";
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["HOME"] = start.Environment["USERPROFILE"] = start.Environment["XDG_CONFIG_HOME"] = BaseDirectory;
        start.Environment["GIT_AUTHOR_NAME"] = start.Environment["GIT_COMMITTER_NAME"] = "Ada Lövelace";
        start.Environment["GIT_AUTHOR_EMAIL"] = start.Environment["GIT_COMMITTER_EMAIL"] = "ada@example.com";
        start.Environment["GIT_AUTHOR_DATE"] = start.Environment["GIT_COMMITTER_DATE"] = time;
        start.Environment["GIT_EDITOR"] = "true";
        start.Environment["LC_ALL"] = "C";

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var writing = Task.Run(() =>
        {
            if (input is not null) process.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(input));
            process.StandardInput.Close();
        });
        var output = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(output);
        process.WaitForExit();
        writing.Wait();
        if (check && process.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error.Result}");
        return (process.ExitCode, output.ToArray(), error.Result);
    }

    public void Write(string path, string content)
    {
        var file = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    /// <summary>Writes a file and commits it.</summary>
    /// <returns>The hash of the new commit.</returns>
    public string Commit(string message, string path = "file.txt", string? content = null)
    {
        Write(path, content ?? message + "\n");
        Git("add", "--", path);
        Git("commit", "-q", "-m", message);
        return Git("rev-parse", "HEAD");
    }

    public void Dispose()
    {
        if (!_ownsBase) return;
        foreach (var file in new DirectoryInfo(BaseDirectory).EnumerateFiles("*", SearchOption.AllDirectories))
            if (file.IsReadOnly) file.IsReadOnly = false;
        Directory.Delete(BaseDirectory, recursive: true);
    }
}
