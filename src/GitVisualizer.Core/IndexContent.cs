using System.Collections.Immutable;

namespace GitVisualizer.Core;

/// <param name="Path">Path from the root of the repository, separated by slashes.</param>
public sealed record FileEntry(string Path, ObjectId Id, int Mode)
{
    /// <summary>The entry refers to a commit of another repository.</summary>
    public bool IsSubmodule => (Mode & 0xF000) == 0xE000;
}

/// <param name="Id">Staged content, null if the file is deleted or has a conflict.</param>
/// <param name="OldPath">Only for renamed files.</param>
public sealed record StagedChange(FileChangeKind Kind, string Path, ObjectId? Id, string? OldPath = null);

/// <summary>The index compared with the commit HEAD points to.</summary>
/// <param name="Changes">Files whose staged content differs from the commit, sorted by path.</param>
/// <param name="Unchanged">All other files in the index, sorted by path.</param>
/// <param name="Committed">Files of the commit, sorted by path.</param>
/// <param name="IsComplete">False if commit or trees are missing. Files that cannot be compared are left out of the index.</param>
public sealed record IndexContent(
    ImmutableArray<StagedChange> Changes,
    ImmutableArray<FileEntry> Unchanged,
    ImmutableArray<FileEntry> Committed,
    bool IsComplete)
{
    /// <returns>Null if the repository has no index.</returns>
    /// <param name="readTree">Returns null if the tree is missing.</param>
    public static IndexContent? Create(RepositoryState state, Func<ObjectId, Tree?> readTree)
    {
        if (state.Index is null && state.IndexProblem is null) return null;
        var files = new FileLister(readTree);
        if (state.Head.Target is { } head)
        {
            if (state.Commits.TryGetValue(head, out var commit)) files.AddTree(commit.Tree, "");
            else files.Unreadable.Add("");
        }
        var committed = files.TakeFiles();
        if (state.Index is not { } index) return new IndexContent([], [], Sort(committed), files.Unreadable.Count == 0);

        files.AddIndex(index);
        var conflicts = index.Where(entry => entry.Stage > 0).Select(entry => entry.Path).ToHashSet();
        var entries = files.TakeFiles().Where(IsComparable).ToList();
        var changes = TreeComparison.CompareFiles(committed.Where(IsComparable), entries);
        var changed = changes.Select(change => change.Path).ToHashSet();
        var ids = entries.ToDictionary(entry => entry.Path, entry => entry.Id);
        return new IndexContent(
            [
                .. changes.Select(change => new StagedChange(change.Kind, change.Path, change.Kind == FileChangeKind.Deleted ? null : ids[change.Path], change.OldPath))
                    .Concat(conflicts.Select(path => new StagedChange(FileChangeKind.Conflicted, path, null)))
                    .OrderBy(change => change.Path, StringComparer.Ordinal)
            ],
            Sort(entries.Where(entry => !changed.Contains(entry.Path))), Sort(committed), files.Unreadable.Count == 0);

        bool IsComparable(FileEntry file) =>
            !conflicts.Contains(file.Path) && !files.Unreadable.Exists(prefix => file.Path.StartsWith(prefix, StringComparison.Ordinal));
    }

    private static ImmutableArray<FileEntry> Sort(IEnumerable<FileEntry> files) => [.. files.OrderBy(file => file.Path, StringComparer.Ordinal)];
}

/// <summary>Collects all files of trees and of the index.</summary>
internal sealed class FileLister(Func<ObjectId, Tree?> readTree)
{
    // Trees that contain each other many times could otherwise exhaust memory and stack.
    private const int MaxFiles = 500_000;
    private const int MaxDepth = 200;

    private Dictionary<string, FileEntry> _files = [];
    private int _treeCount;

    /// <summary>Beginning of all paths whose files are unknown. It is empty or ends with a slash.</summary>
    public List<string> Unreadable { get; } = [];

    public ICollection<FileEntry> TakeFiles()
    {
        var result = _files.Values;
        (_files, _treeCount) = ([], 0);
        return result;
    }

    /// <summary>
    /// Adds the files that would be part of a commit. An entry created with "git add --intent-to-add" does not contain any change yet,
    /// and a file with a conflict has no content that could be committed.
    /// </summary>
    public void AddIndex(ImmutableArray<IndexEntry> index)
    {
        foreach (var entry in index.Where(entry => entry is { Stage: 0, IntentToAdd: false }))
        {
            // A sparse index contains one entry for a directory without any changes.
            if ((entry.Mode & 0xF000) == 0x4000) AddTree(entry.Id, entry.Path.EndsWith('/') ? entry.Path : entry.Path + "/");
            else _files.TryAdd(entry.Path, new FileEntry(entry.Path, entry.Id, entry.Mode));
        }
    }

    public void AddTree(ObjectId id, string prefix, int depth = 0)
    {
        if (depth > MaxDepth || _files.Count + _treeCount++ > MaxFiles || readTree(id) is not { } tree)
        {
            Unreadable.Add(prefix);
            return;
        }
        foreach (var entry in tree.Entries)
        {
            var path = prefix + entry.Name;
            if (entry.IsTree) AddTree(entry.Id, path + "/", depth + 1);
            else _files.TryAdd(path, new FileEntry(path, entry.Id, entry.Mode));
        }
    }
}
