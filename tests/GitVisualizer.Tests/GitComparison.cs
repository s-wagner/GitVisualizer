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
        CompareDanglingObjects(repository, reader, state, objects);
        return state;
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
