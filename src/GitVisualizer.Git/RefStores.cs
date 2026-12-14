using System.Text;
using GitVisualizer.Core;

namespace GitVisualizer.Git;

/// <summary>Ref as stored, either with the id of an object or with the name of another ref.</summary>
internal sealed record StoredRef(ObjectId? Id, string? SymbolicTarget);

/// <summary>Reads refs including HEAD of one worktree.</summary>
internal interface IRefStore
{
    /// <summary>The result contains HEAD and, depending on the format, other names outside of refs/.</summary>
    Dictionary<string, StoredRef> ReadRefs(ICollection<string> problems);

    /// <summary>HEAD of a worktree given by its Git directory.</summary>
    StoredRef? ReadHead(string gitDirectory);

    /// <summary>Stash entries, the newest first.</summary>
    List<ObjectId> ReadStashes();

    /// <summary>Ids of objects that refs pointed to at some time. They do not have to exist any more.</summary>
    HashSet<ObjectId> ReadLoggedIds();
}

/// <summary>Refs stored in single files and in packed-refs.</summary>
internal sealed class FileRefStore(RepositoryLocation location) : IRefStore
{
    private const string SymbolicPrefix = "ref:";

    /// <summary>These refs belong to a single worktree, all others are shared.</summary>
    private static readonly string[] WorktreeRefs = ["refs/bisect/", "refs/worktree/", "refs/rewritten/"];

    public Dictionary<string, StoredRef> ReadRefs(ICollection<string> problems)
    {
        var refs = new Dictionary<string, StoredRef>();
        // Single files come first because Git writes packed-refs before it deletes them.
        ReadDirectory(new DirectoryInfo(Path.Combine(location.CommonDirectory, "refs")), "refs/", refs, problems);
        if (location.IsLinkedWorktree)
        {
            foreach (var name in refs.Keys.Where(IsWorktreeRef).ToList()) refs.Remove(name);
            var own = new Dictionary<string, StoredRef>();
            ReadDirectory(new DirectoryInfo(Path.Combine(location.GitDirectory, "refs")), "refs/", own, problems);
            foreach (var (name, value) in own.Where(pair => IsWorktreeRef(pair.Key))) refs[name] = value;
        }
        ReadPackedRefs(refs, problems);
        if (ReadHead(location.GitDirectory) is { } head) refs["HEAD"] = head;
        return refs;
    }

    public StoredRef? ReadHead(string gitDirectory) =>
        GitFiles.TryReadText(Path.Combine(gitDirectory, "HEAD")) is { } text ? Parse(text) : null;

    public List<ObjectId> ReadStashes()
    {
        var result = ReadLog(Path.Combine(location.CommonDirectory, "logs", "refs", "stash")).ToList();
        result.Reverse();
        return result;
    }

    public HashSet<ObjectId> ReadLoggedIds()
    {
        var result = new HashSet<ObjectId>();
        var directories = new Stack<string>([Path.Combine(location.CommonDirectory, "logs"), Path.Combine(location.GitDirectory, "logs")]);
        while (directories.TryPop(out var directory))
        {
            foreach (var entry in GitFiles.List(directory))
            {
                // A link could lead out of the repository or back to a parent directory.
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (entry is DirectoryInfo) directories.Push(entry.FullName);
                else result.UnionWith(ReadLog(entry.FullName));
            }
        }
        return result;
    }

    /// <returns>The new id of every entry, the oldest first.</returns>
    private static IEnumerable<ObjectId> ReadLog(string path)
    {
        var text = GitFiles.TryReadAllBytes(path) is { } bytes ? Encoding.UTF8.GetString(bytes) : "";
        foreach (var line in text.Split('\n'))
        {
            // Format: old-id new-id name <email> seconds offset TAB message
            var start = line.IndexOf(' ') + 1;
            var end = line.IndexOf(' ', start);
            if (end > 0 && ObjectId.TryParse(line.AsSpan(start..end), out var id)) yield return id;
        }
    }

    private static bool IsWorktreeRef(string name) => WorktreeRefs.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

    private static void ReadDirectory(
        DirectoryInfo directory, string prefix, Dictionary<string, StoredRef> refs, ICollection<string> problems)
    {
        // A link could lead out of the repository or back to a parent directory.
        if (directory.Attributes != (FileAttributes)(-1) && directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        foreach (var entry in GitFiles.List(directory.FullName))
        {
            var name = prefix + entry.Name;
            if (entry is DirectoryInfo child)
            {
                ReadDirectory(child, name + "/", refs, problems);
            }
            else if (!entry.Name.EndsWith(".lock", StringComparison.Ordinal) && GitFiles.TryReadText(entry.FullName) is { } text)
            {
                if (Parse(text) is { } value) refs[name] = value;
                else problems.Add($"{name} does not contain a valid target.");
            }
        }
    }

    private static StoredRef? Parse(string text)
    {
        if (text.StartsWith(SymbolicPrefix, StringComparison.Ordinal))
            return new StoredRef(null, text[SymbolicPrefix.Length..].Trim());
        return ObjectId.TryParse(text.AsSpan().Trim(), out var id) ? new StoredRef(id, null) : null;
    }

    private void ReadPackedRefs(Dictionary<string, StoredRef> refs, ICollection<string> problems)
    {
        if (GitFiles.TryReadAllBytes(Path.Combine(location.CommonDirectory, "packed-refs")) is not { } bytes) return;
        foreach (var line in Encoding.UTF8.GetString(bytes).Split('\n'))
        {
            // Lines with ^ contain the target of the preceding tag, which is read from the tag itself.
            if (line.Length == 0 || line[0] is '#' or '^') continue;
            var space = line.IndexOf(' ');
            if (space > 0 && ObjectId.TryParse(line.AsSpan(0, space), out var id))
                refs.TryAdd(line[(space + 1)..].Trim(), new StoredRef(id, null));
            else
                problems.Add("packed-refs contains an invalid line.");
        }
    }
}

/// <summary>Refs stored in the binary reftable format.</summary>
internal sealed class ReftableRefStore(RepositoryLocation location) : IRefStore
{
    private const int MaxAttempts = 5;

    public Dictionary<string, StoredRef> ReadRefs(ICollection<string> problems)
    {
        var refs = ReadStack(location.CommonDirectory).Refs;
        if (!location.IsLinkedWorktree) return refs;

        // HEAD and similar names of the main worktree do not matter here.
        foreach (var name in refs.Keys.Where(name => !name.StartsWith("refs/", StringComparison.Ordinal)).ToList()) refs.Remove(name);
        foreach (var (name, value) in ReadStack(location.GitDirectory).Refs) refs[name] = value;
        return refs;
    }

    public StoredRef? ReadHead(string gitDirectory) => ReadStack(gitDirectory).Refs.GetValueOrDefault("HEAD");

    public List<ObjectId> ReadStashes() =>
        ReadStack(location.CommonDirectory).Logs
            .Where(log => log.Key.RefName == "refs/stash")
            .OrderByDescending(log => log.Key.UpdateIndex)
            .Select(log => log.Value)
            .ToList();

    public HashSet<ObjectId> ReadLoggedIds()
    {
        var result = ReadStack(location.CommonDirectory).Logs.Values.ToHashSet();
        if (location.IsLinkedWorktree) result.UnionWith(ReadStack(location.GitDirectory).Logs.Values);
        return result;
    }

    private static (Dictionary<string, StoredRef> Refs, Dictionary<(string RefName, ulong UpdateIndex), ObjectId> Logs)
        ReadStack(string gitDirectory)
    {
        var directory = Path.Combine(gitDirectory, "reftable");
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var refs = new Dictionary<string, StoredRef>();
            var logs = new Dictionary<(string, ulong), ObjectId>();
            var names = (GitFiles.TryReadText(Path.Combine(directory, "tables.list")) ?? "")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var complete = true;
            // Later tables override earlier ones.
            foreach (var name in names)
            {
                if (Path.GetFileName(name) != name) throw new CorruptDataException("tables.list contains an invalid name.");
                if (GitFiles.TryReadAllBytes(Path.Combine(directory, name)) is not { } bytes)
                {
                    // Git has merged the tables in the meantime.
                    complete = false;
                    break;
                }
                new Reftable(bytes).AddTo(refs, logs);
            }
            if (complete) return (refs, logs);
        }
        throw new IOException("The refs are changing too fast.");
    }
}
