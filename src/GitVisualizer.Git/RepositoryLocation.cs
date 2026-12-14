using GitVisualizer.Core;

namespace GitVisualizer.Git;

/// <summary>Paths and format of a repository.</summary>
/// <param name="GitDirectory">Directory with HEAD and the index.</param>
/// <param name="CommonDirectory">Directory with objects and refs. It differs only in linked worktrees.</param>
internal sealed record RepositoryLocation(
    string RootDirectory,
    string GitDirectory,
    string CommonDirectory,
    bool HasIndex,
    bool UsesSha256,
    bool UsesReftable)
{
    /// <summary>Extensions that do not change how the displayed data is stored.</summary>
    private static readonly string[] HarmlessExtensions =
        ["noop", "noop-v1", "partialclone", "preciousobjects", "worktreeconfig", "relativeworktrees"];

    public int HashLength => UsesSha256 ? 32 : 20;

    public bool IsLinkedWorktree => GitDirectory != CommonDirectory;

    /// <summary>The Git directories of all worktrees with the prefix of their refs as used by Git. The opened one is the first.</summary>
    public IEnumerable<(string GitDirectory, string Prefix)> ListWorktrees()
    {
        yield return (GitDirectory, "");
        if (IsLinkedWorktree) yield return (CommonDirectory, "main-worktree/");
        foreach (var worktree in GitFiles.List(Path.Combine(CommonDirectory, "worktrees")).OrderBy(entry => entry.Name, StringComparer.Ordinal))
            if (worktree is DirectoryInfo && worktree.FullName != GitDirectory) yield return (worktree.FullName, $"worktrees/{worktree.Name}/");
    }

    /// <summary>Searches the given directory and its parents for a repository.</summary>
    public static RepositoryLocation Find(string path)
    {
        try
        {
            var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!Directory.Exists(start)) throw new RepositoryException($"The folder '{path}' does not exist.");

            for (var directory = start; directory is not null; directory = Path.GetDirectoryName(directory))
            {
                var dotGit = Path.Combine(directory, ".git");
                if (IsGitDirectory(dotGit)) return Create(directory, dotGit);
                if (File.Exists(dotGit)) return Create(directory, ReadGitFile(dotGit));
                if (IsGitDirectory(directory)) return Create(directory, directory);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new RepositoryException($"'{path}' cannot be read because access to its files is denied.", e);
        }
        catch (Exception e) when (e is IOException or CorruptDataException or ArgumentException or NotSupportedException)
        {
            throw new RepositoryException($"'{path}' cannot be read: {e.Message}", e);
        }
        throw new NotARepositoryException(path);
    }

    /// <summary>False as soon as the repository was deleted or moved.</summary>
    public bool StillExists() => IsGitDirectory(GitDirectory);

    private static bool IsGitDirectory(string directory)
    {
        // Opening instead of testing for existence reports missing permissions.
        if (!Directory.Exists(directory) || GitFiles.TryReadText(Path.Combine(directory, "HEAD")) is null) return false;
        return File.Exists(Path.Combine(directory, "commondir"))
            || Directory.Exists(Path.Combine(directory, "objects")) && Directory.Exists(Path.Combine(directory, "refs"));
    }

    private static string ReadGitFile(string file)
    {
        const string prefix = "gitdir:";
        var text = GitFiles.TryReadText(file)?.Trim() ?? "";
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
            throw new CorruptDataException($"{file} does not refer to a Git directory.");
        var target = Path.GetFullPath(text[prefix.Length..].Trim(), Path.GetDirectoryName(file)!);
        if (!IsGitDirectory(target))
            throw new CorruptDataException($"{file} refers to '{target}', which is not a Git directory.");
        return target;
    }

    private static RepositoryLocation Create(string root, string gitDirectory)
    {
        var common = gitDirectory;
        if (GitFiles.TryReadText(Path.Combine(gitDirectory, "commondir")) is { } relative)
            common = Path.TrimEndingDirectorySeparator(Path.GetFullPath(relative.Trim(), gitDirectory));

        var config = GitConfig.Parse(GitFiles.TryReadText(Path.Combine(common, "config")) ?? "");
        var (sha256, reftable) = CheckFormat(config);
        var hasIndex = common != gitDirectory || !config.GetBool("core.bare");
        return new RepositoryLocation(root, gitDirectory, common, hasIndex, sha256, reftable);
    }

    private static (bool Sha256, bool Reftable) CheckFormat(GitConfig config)
    {
        var version = config["core.repositoryformatversion"] ?? "0";
        if (version is not ("0" or "1")) throw new UnsupportedFormatException($"repository format version {version}");

        bool sha256 = false, reftable = false;
        if (version == "0")
        {
            // Git rejects these extensions in version 0 and ignores all others that it does not know.
            string[] versionOneOnly = ["objectformat", "refstorage", "relativeworktrees", "noop-v1"];
            if (versionOneOnly.FirstOrDefault(name => config[$"extensions.{name}"] is not null) is { } invalid)
                throw new UnsupportedFormatException($"extension '{invalid}' in repository format version 0");
            return (sha256, reftable);
        }

        foreach (var (key, value) in config.Values)
        {
            if (!key.StartsWith("extensions.", StringComparison.Ordinal)) continue;
            var name = key["extensions.".Length..];
            switch (name, value.ToLowerInvariant())
            {
                case ("objectformat", "sha1") or ("refstorage", "files"): break;
                case ("objectformat", "sha256"): sha256 = true; break;
                case ("refstorage", "reftable"): reftable = true; break;
                case ("objectformat" or "refstorage", _): throw new UnsupportedFormatException($"{name} = {value}");
                default:
                    if (!HarmlessExtensions.Contains(name)) throw new UnsupportedFormatException($"extension '{name}'");
                    break;
            }
        }
        return (sha256, reftable);
    }
}
