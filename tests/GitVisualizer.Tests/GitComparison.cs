using System.Globalization;
using System.Text;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.Tests;

/// <summary>Compares everything the reader delivers with the output of Git.</summary>
internal static class GitComparison
{
    public static RepositoryState AssertMatchesGit(TestRepository repository)
    {
        var reader = GitRepositoryReader.Open(repository.Root);
        var state = reader.ReadState();
        Assert.Empty(state.Problems);

        var objects = CompareObjects(repository, reader);
        CompareCommits(repository, state, objects);
        CompareRefs(repository, state);
        CompareReachability(repository, state, objects);
        CompareTrees(repository, reader, objects);
        CompareIndex(repository, state);
        CompareIndexContent(repository, reader, state);
        CompareDanglingObjects(repository, reader, state, objects);
        CompareTracking(repository, state);
        CompareChanges(repository, reader, state);
        CompareReachableState(repository, state);
        CompareLog(repository, state);
        return state;
    }

    /// <summary>The first result must only differ by the unreachable commits.</summary>
    private static void CompareReachableState(TestRepository repository, RepositoryState complete)
    {
        var state = GitRepositoryReader.Open(repository.Root).ReadReachableState();
        Assert.False(state.IsComplete);
        Assert.True(complete.IsComplete);
        Assert.Empty(state.Problems);
        Assert.Equal(complete.Commits.Keys.Except(complete.UnreachableCommits).Order(), state.Commits.Keys.Order());
        Assert.Empty(state.UnreachableCommits);
        Assert.Equal(complete.Refs, state.Refs);
        Assert.Equal(complete.Head, state.Head);
        Assert.Equal(complete.Stashes, state.Stashes);
    }

    private static void CompareTracking(TestRepository repository, RepositoryState state)
    {
        var expected = Lines(repository.Git("for-each-ref", "--format=%(refname) %(upstream) %(upstream:track)", "refs/heads"))
            .Where(line => line.Split(' ')[1].Length > 0).Select(line => line.TrimEnd());
        var actual = Ancestry.GetTracking(state).Select(pair =>
        {
            var tracking = pair.Value;
            string[] parts = [tracking.Ahead > 0 ? $"ahead {tracking.Ahead}" : "", tracking.Behind > 0 ? $"behind {tracking.Behind}" : ""];
            var text = tracking.Exists ? string.Join(", ", parts.Where(part => part.Length > 0)) : "gone";
            return $"{pair.Key} {tracking.Upstream} {(text.Length > 0 ? $"[{text}]" : "")}".TrimEnd();
        });
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
    }

    private static void CompareChanges(TestRepository repository, GitRepositoryReader reader, RepositoryState state)
    {
        foreach (var commit in state.Commits.Values.Where(commit => !state.ShallowCommits.Contains(commit.Id)).OrderBy(commit => commit.Id).Take(25))
        {
            var parent = commit.Parents.IsEmpty ? null : state.Commits.GetValueOrDefault(commit.Parents[0]);
            string[] range = parent is null ? ["--root", commit.Id.ToString()] : [parent.Id.ToString(), commit.Id.ToString()];
            var expected = ReadChanges(repository, ["diff-tree", "-r", "-z", "-M100%", "--no-commit-id", "--name-status", .. range]);
            var changes = TreeComparison.Compare(parent?.Tree, commit.Tree, reader.ReadTree);
            Assert.True(changes.IsComplete);
            Assert.Equal(expected, changes.Files.Select(change => Format(change.Kind, change.Path, change.OldPath)).Order(StringComparer.Ordinal));
        }
    }

    private static IEnumerable<string> ReadChanges(TestRepository repository, string[] arguments)
    {
        var output = Encoding.UTF8.GetString(repository.GitBytes(arguments)).Split('\0');
        var result = new List<string>();
        for (var i = 0; i + 1 < output.Length;)
        {
            var kind = output[i++][0];
            result.Add(kind == 'R' ? $"R {output[i++]} > {output[i++]}" : $"{(kind == 'T' ? 'M' : kind)} {output[i++]}");
        }
        return result.Order(StringComparer.Ordinal);
    }

    private static string Format(FileChangeKind kind, string path, string? oldPath) => kind switch
    {
        FileChangeKind.Renamed => $"R {oldPath} > {path}",
        FileChangeKind.Conflicted => $"U {path}", // Git calls these files unmerged.
        _ => $"{kind.ToString()[0]} {path}"
    };

    public static void CompareIndexContent(TestRepository repository, GitRepositoryReader reader, RepositoryState state)
    {
        var content = IndexContent.Create(state, reader.ReadTree);
        if (state.Index is null)
        {
            Assert.Null(content);
            return;
        }
        Assert.NotNull(content);
        Assert.True(content.IsComplete);
        Assert.Equal(ReadChanges(repository, ["diff", "--cached", "-z", "-M100%", "--name-status"]),
            content.Changes.Select(change => Format(change.Kind, change.Path, change.OldPath)).Order(StringComparer.Ordinal));

        var committed = state.Head.Target is null ? []
            : Encoding.UTF8.GetString(repository.GitBytes(["ls-tree", "-r", "-z", "HEAD"])).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(committed.Order(StringComparer.Ordinal), content.Committed.Select(Describe).Order(StringComparer.Ordinal));
        var changed = content.Changes.SelectMany(change => new[] { change.Path, change.OldPath }).ToHashSet();
        Assert.Equal(content.Committed.Where(file => !changed.Contains(file.Path)), content.Unchanged);

        static string Describe(FileEntry file) => $"{Convert.ToString(file.Mode, 8)} {(file.IsSubmodule ? "commit" : "blob")} {file.Id}\t{file.Path}";
    }

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static Dictionary<string, string> CompareObjects(TestRepository repository, GitRepositoryReader reader)
    {
        var expected = Lines(repository.Git("cat-file", "--batch-all-objects", "--batch-check=%(objectname) %(objecttype)"))
            .Select(line => line.Split(' ')).ToDictionary(parts => parts[0], parts => parts[1]);
        Assert.Equal(expected.Count, reader.ReadState().ObjectCount);

        var output = repository.GitBytes(["cat-file", "--batch"], string.Concat(expected.Keys.Select(id => id + "\n")));
        var position = 0;
        while (position < output.Length)
        {
            var end = Array.IndexOf(output, (byte)'\n', position);
            var header = Encoding.ASCII.GetString(output, position, end - position).Split(' ');
            var size = int.Parse(header[2], CultureInfo.InvariantCulture);
            var actual = reader.ReadObject(ObjectId.Parse(header[0]));
            Assert.NotNull(actual);
            Assert.Equal(header[1], actual.Value.Type.ToString().ToLowerInvariant());
            Assert.True(output.AsSpan(end + 1, size).SequenceEqual(actual.Value.Data), $"Content of {header[0]} differs.");
            position = end + 1 + size + 1;
        }
        return expected;
    }

    private static void CompareCommits(TestRepository repository, RepositoryState state, Dictionary<string, string> objects)
    {
        var ids = objects.Where(pair => pair.Value == "commit").Select(pair => pair.Key).Order().ToList();
        Assert.Equal(ids, state.Commits.Keys.Select(id => id.ToString()).Order());
        if (ids.Count == 0) return;

        const string format = "--format=%H%x00%T%x00%P%x00%an%x00%ae%x00%at%x00%cn%x00%ce%x00%ct%x00%B%x00";
        var expected = Encoding.UTF8.GetString(repository.GitBytes(
            ["log", "--no-walk=unsorted", "--stdin", "--encoding=UTF-8", format], string.Concat(ids.Select(id => id + "\n")))).Split('\0');
        for (var i = 0; i + 9 < expected.Length; i += 10)
        {
            var commit = state.Commits[ObjectId.Parse(expected[i].Trim())];
            Assert.Equal(expected[i + 1], commit.Tree.ToString());
            // Git hides the parents that are cut off in a shallow clone.
            if (!state.ShallowCommits.Contains(commit.Id))
                Assert.Equal(expected[i + 2], string.Join(' ', commit.Parents));
            Assert.Equal(expected[i + 3], commit.Author.Name);
            Assert.Equal(expected[i + 4], commit.Author.Email);
            Assert.Equal(expected[i + 5], commit.Author.When.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            Assert.Equal(expected[i + 6], commit.Committer.Name);
            Assert.Equal(expected[i + 7], commit.Committer.Email);
            Assert.Equal(expected[i + 8], commit.Committer.When.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            Assert.Equal(expected[i + 9].TrimEnd('\n'), commit.Message.TrimEnd('\n'));
        }
    }

    private static void CompareRefs(TestRepository repository, RepositoryState state)
    {
        var expected = Lines(repository.Git("for-each-ref", "--format=%(refname) %(objectname) %(symref)"));
        Assert.Equal(expected.Order(StringComparer.Ordinal),
            state.Refs.Where(r => r.Target is not null).Select(r => $"{r.Name} {r.Target} {r.SymbolicTarget}").Order(StringComparer.Ordinal));
        var existing = state.Refs.Where(r => r.Target is not null).ToList();
        var peeled = Lines(Encoding.UTF8.GetString(repository.GitBytes(
            ["cat-file", "--batch-check=%(objectname)"], string.Concat(existing.Select(r => r.Name + "^{}\n")))));
        Assert.Equal(peeled, existing.Select(r => r.Peeled.ToString()));

        var (exitCode, _) = repository.TryGit("symbolic-ref", "-q", "HEAD");
        Assert.Equal(exitCode != 0, state.Head.IsDetached);
        if (exitCode == 0) Assert.Equal(repository.Git("symbolic-ref", "HEAD"), state.Head.Branch);
        if (state.Head.Target is { } target) Assert.Equal(repository.Git("rev-parse", "HEAD"), target.ToString());
        else Assert.NotEqual(0, repository.TryGit("rev-parse", "--verify", "-q", "HEAD").ExitCode);
    }

    private static void CompareReachability(TestRepository repository, RepositoryState state, Dictionary<string, string> objects)
    {
        List<string> arguments = ["rev-list", "--all", .. state.Stashes.Select(id => id.ToString())];
        if (state.Head.Target is not null) arguments.Add("HEAD");
        arguments.AddRange(state.OtherWorktrees.Select(other => other.Head.Target?.ToString()).OfType<string>());
        var reachable = Lines(repository.Git([.. arguments])).ToHashSet();
        var expected = objects.Where(pair => pair.Value == "commit" && !reachable.Contains(pair.Key)).Select(pair => pair.Key);
        Assert.Equal(expected.Order(), state.UnreachableCommits.Select(id => id.ToString()).Order());

        var stashes = state.Refs.Any(r => r.Name == "refs/stash") ? Lines(repository.Git("log", "-g", "--format=%H", "refs/stash")) : [];
        // After the reflog has expired, only the latest entry is left.
        if (stashes.Length == 0 && state.Stashes.Length > 0) stashes = [repository.Git("rev-parse", "refs/stash")];
        Assert.Equal(stashes, state.Stashes.Select(id => id.ToString()));
    }

    private static void CompareLog(TestRepository repository, RepositoryState state)
    {
        // Git lists the newest entry first.
        foreach (var name in state.Refs.Where(r => r is { Target: not null, SymbolicTarget: null }).Select(r => r.Name).Take(8).Append("HEAD"))
        {
            var entries = state.Log.Where(entry => entry.RefName == name).Reverse().ToList();
            if (entries.Count == 0 || entries[0].New is not { } last || !state.Commits.ContainsKey(last)) continue;
            var expected = Lines(repository.Git("log", "-g", "--format=%H %gd %gs", "--date=unix", name, "--"));
            Assert.Equal(expected.Select(line => line[..line.IndexOf(' ')] + line[line.IndexOf("@{", StringComparison.Ordinal)..].TrimEnd()),
                entries.Where(entry => entry.New is not null).Select(entry => $"{entry.New}@{{{entry.When.ToUnixTimeSeconds()}}} {entry.Message}".TrimEnd()));
        }
    }

    private static void CompareTrees(TestRepository repository, GitRepositoryReader reader, Dictionary<string, string> objects)
    {
        foreach (var id in objects.Where(pair => pair.Value == "tree").Select(pair => pair.Key).Take(40))
        {
            var expected = Encoding.UTF8.GetString(repository.GitBytes(["ls-tree", "-z", id])).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            var tree = reader.ReadTree(ObjectId.Parse(id));
            Assert.NotNull(tree);
            Assert.Equal(expected, tree.Entries.Select(entry =>
                $"{Convert.ToString(entry.Mode, 8).PadLeft(6, '0')} {(entry.IsTree ? "tree" : entry.IsSubmodule ? "commit" : "blob")} {entry.Id}\t{entry.Name}"));
        }
    }

    private static void CompareIndex(TestRepository repository, RepositoryState state)
    {
        if (state.Index is not { } index) return;
        var expected = Encoding.UTF8.GetString(repository.GitBytes(["ls-files", "-s", "-z"])).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected, index.Select(entry => $"{Convert.ToString(entry.Mode, 8)} {entry.Id} {entry.Stage}\t{entry.Path}"));
    }

    private static void CompareDanglingObjects(
        TestRepository repository, GitRepositoryReader reader, RepositoryState state, Dictionary<string, string> objects)
    {
        // Git treats objects of unreachable commits as unreachable, so these commits are passed as additional roots.
        // Roots given explicitly replace refs and index, which therefore have to be listed as well.
        var roots = state.Commits.Keys.Select(id => id.ToString())
            .Concat(state.Refs.Select(r => r.Target).OfType<ObjectId>().Select(id => id.ToString()))
            .Concat(state.Index?.Where(entry => entry.Mode >> 12 != 0xE).Select(entry => entry.Id.ToString()) ?? []);
        var used = Lines(Encoding.UTF8.GetString(repository.GitBytes(
                ["rev-list", "--objects", "--no-object-names", "--stdin"], string.Concat(roots.Distinct().Select(id => id + "\n")))))
            .ToHashSet();
        var expected = objects.Where(pair => pair.Value != "commit" && !used.Contains(pair.Key)).Select(pair => pair.Key);
        Assert.Equal(expected.Order(), reader.FindDanglingObjects(state).Keys.Select(id => id.ToString()).Order());
    }
}
