using System.Collections.Immutable;
using System.Diagnostics;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.Tests;

public class LayoutTests(ITestOutputHelper output)
{
    private static ObjectId Id(int number)
    {
        var bytes = new byte[20];
        BitConverter.TryWriteBytes(bytes, number * 2654435761L);
        BitConverter.TryWriteBytes(bytes.AsSpan(8), number);
        return new ObjectId(bytes);
    }

    private static Commit CreateCommit(int number, params int[] parents)
    {
        var signature = new Signature("A", "a@example.com", DateTimeOffset.UnixEpoch.AddMinutes(number));
        return new Commit(Id(number), Id(-1), [.. parents.Select(Id)], signature, signature, $"Commit {number}");
    }

    private static RepositoryState CreateState(IEnumerable<Commit> commits, params (string Name, int Commit)[] branches)
    {
        var byId = commits.ToImmutableDictionary(commit => commit.Id);
        var reachable = new HashSet<ObjectId>();
        var pending = new Stack<ObjectId>(branches.Select(branch => Id(branch.Commit)));
        while (pending.TryPop(out var id))
            if (reachable.Add(id)) foreach (var parent in byId[id].Parents) pending.Push(parent);
        return new RepositoryState
        {
            Head = new Head("refs/heads/" + branches[0].Name, Id(branches[0].Commit)),
            Refs = [.. branches.Select(branch => new Ref("refs/heads/" + branch.Name, Id(branch.Commit), null, Id(branch.Commit)))],
            Upstreams = ImmutableDictionary<string, string>.Empty,
            IsComplete = true,
            Stashes = [],
            OtherWorktrees = [],
            Log = [],
            Commits = byId,
            UnreachableCommits = [.. byId.Keys.Where(id => !reachable.Contains(id))],
            MissingCommits = [],
            ShallowCommits = [],
            Index = [],
            IndexProblem = null,
            Operations = RepositoryOperations.None,
            ObjectCount = byId.Count,
            Problems = []
        };
    }

    private static int LaneOf(HistoryLayout layout, int commit) => layout.ById[Id(commit)].Lane;

    private static void AssertValid(HistoryLayout layout)
    {
        for (var row = 0; row < layout.Nodes.Length; row++) Assert.Equal(row, layout.Nodes[row].Row);
        var rowsByLane = layout.Nodes.ToLookup(node => node.Lane, node => node.Row);
        foreach (var edge in layout.Edges)
        {
            if (edge.Parent is not { } parent) continue;
            Assert.True(parent.Row > edge.Child.Row, "Parents are below their children.");
            if (parent.Row > edge.Child.Row + 1)
                Assert.DoesNotContain(rowsByLane[edge.Lane], row => row > edge.Child.Row && row < parent.Row);
        }
        // Unrelated edges never share a line, otherwise they could not be told apart.
        foreach (var group in layout.Edges.Where(edge => edge.Parent is not null && edge.Parent.Row > edge.Child.Row + 1).GroupBy(edge => edge.Lane))
        {
            var edges = group.ToList();
            for (var i = 0; i < edges.Count; i++)
                for (var j = i + 1; j < edges.Count; j++)
                    Assert.True(edges[i].Child == edges[j].Child || edges[i].Parent == edges[j].Parent
                        || edges[i].Parent!.Row <= edges[j].Child.Row || edges[j].Parent!.Row <= edges[i].Child.Row);
        }
    }

    [Fact]
    public void MainIsStraightAndBranchIsBesideIt()
    {
        Commit[] commits = [CreateCommit(1), CreateCommit(2, 1), CreateCommit(3, 2), CreateCommit(4, 2), CreateCommit(5, 4), CreateCommit(6, 3, 5)];
        var layout = HistoryLayout.Create(CreateState(commits, ("main", 6), ("feature", 5)));
        AssertValid(layout);
        Assert.All(new[] { 1, 2, 3, 6 }, commit => Assert.Equal(0, LaneOf(layout, commit)));
        Assert.All(new[] { 4, 5 }, commit => Assert.Equal(1, LaneOf(layout, commit)));
        Assert.Equal(2, layout.LaneCount);
    }

    [Fact]
    public void LanesAreStableDuringCommitAmendMergeAndRebase()
    {
        List<Commit> commits = [CreateCommit(1), CreateCommit(2, 1), CreateCommit(3, 1)];
        var layout = HistoryLayout.Create(CreateState(commits, ("main", 2), ("feature", 3)));
        AssertValid(layout);

        Update("commit", [CreateCommit(4, 3)], ("main", 2), ("feature", 4));
        Update("amend", [CreateCommit(5, 3)], ("main", 2), ("feature", 5));
        Update("rebase", [CreateCommit(6, 2), CreateCommit(7, 6)], ("main", 2), ("feature", 7));
        Update("fast-forward", [], ("main", 7), ("feature", 7));
        Update("merge", [CreateCommit(8, 7), CreateCommit(9, 7), CreateCommit(10, 8, 9)], ("main", 10), ("feature", 9));
        Update("reset", [], ("main", 2), ("feature", 9));

        void Update(string action, Commit[] added, params (string, int)[] branches)
        {
            commits.AddRange(added);
            var next = HistoryLayout.Create(CreateState(commits, branches), layout);
            AssertValid(next);
            foreach (var node in layout.Nodes) Assert.True(node.Lane == next.ById[node.Commit.Id].Lane, $"{node.Commit.Subject} moved after {action}.");
            output.WriteLine($"{action}: {next.LaneCount} lanes");
            layout = next;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void RandomHistoriesAreValidStableAndDeterministic(int seed)
    {
        var random = new Random(seed);
        var commits = new List<Commit> { CreateCommit(0) };
        var tips = new List<int> { 0 };
        HistoryLayout? layout = null;
        for (var number = 1; number <= 400; number++)
        {
            var branch = random.Next(tips.Count);
            switch (random.Next(10))
            {
                case 0: commits.Add(CreateCommit(number)); tips.Add(number); break;
                case 1 or 2: commits.Add(CreateCommit(number, tips[branch])); tips.Add(number); break;
                case 3 or 4 when tips.Count > 1:
                    var other = (branch + 1) % tips.Count;
                    if (tips[other] == tips[branch]) goto default;
                    commits.Add(CreateCommit(number, tips[branch], tips[other]));
                    tips[branch] = number;
                    if (random.Next(2) == 0) tips.RemoveAt(other);
                    break;
                case 5: commits.Add(CreateCommit(number, commits[random.Next(commits.Count)].Parents.IsEmpty ? 0 : number - 1)); tips[branch] = number; break;
                default: commits.Add(CreateCommit(number, tips[branch])); tips[branch] = number; break;
            }
            var branches = tips.Select((tip, i) => (i == 0 ? "main" : $"b{i}", tip)).ToArray();
            var state = CreateState(commits, branches);
            var next = HistoryLayout.Create(state, layout);
            if (layout is not null) foreach (var node in layout.Nodes) Assert.Equal(node.Lane, next.ById[node.Commit.Id].Lane);
            Assert.Equal(next.Nodes, HistoryLayout.Create(state, layout).Nodes);
            if (number % 20 == 0) AssertValid(next);
            if (number % 50 == 0) AssertValid(HistoryLayout.Create(state, next, new HistoryOptions { CollapseSections = true, ShowUnreachable = number % 100 == 0 }));
            layout = next;
        }
        var fresh = HistoryLayout.Create(CreateState(commits, [.. tips.Select((tip, i) => (i == 0 ? "main" : $"b{i}", tip))]));
        AssertValid(fresh);
        output.WriteLine($"{tips.Count} branches, {layout!.LaneCount} lanes after 400 updates, {fresh.LaneCount} lanes when opened again");
    }

    [Fact]
    public void LongSectionsCanBeCollapsed()
    {
        // 1 to 10 are linear, then the history is divided into 11 to 20 and 21 to 23.
        var commits = Enumerable.Range(1, 23).Select(i => i == 1 ? CreateCommit(1) : CreateCommit(i, i == 21 ? 10 : i - 1)).ToList();
        var state = CreateState(commits, ("main", 20), ("feature", 23), ("old", 5));
        var all = HistoryLayout.Create(state);
        var options = new HistoryOptions { CollapseSections = true };
        var collapsed = HistoryLayout.Create(state, all, options);
        AssertValid(collapsed);

        // 6 to 9 are too short for a section, 1 to 4 as well because 1 has no parent.
        var section = Assert.Single(collapsed.Nodes, node => node.Kind == CommitNodeKind.Section);
        Assert.Equal(Enumerable.Range(11, 9).Reverse().Select(Id), section.Section.Select(commit => commit.Id));
        Assert.Equal(Id(11), section.Commit.Id);
        Assert.Equal(commits.Count - 8, collapsed.Nodes.Length);
        Assert.Same(section, collapsed.ById[Id(15)]);
        Assert.Same(section, Assert.Single(collapsed.Edges, edge => edge.Child.Commit.Id == Id(20)).Parent);
        Assert.Equal(Id(10), Assert.Single(collapsed.Edges, edge => edge.Child == section).ParentId);
        Assert.All(collapsed.Nodes, node => Assert.Equal(all.ById[node.Commit.Id].Lane, node.Lane));

        var expanded = HistoryLayout.Create(state, collapsed, options with { ExpandedCommits = [Id(15)] });
        Assert.Equal(commits.Count, expanded.Nodes.Length);
        Assert.Equal(all.Nodes.Select(node => node.Lane), expanded.Nodes.Select(node => node.Lane));
    }

    [Fact]
    public void UnreachableCommitsCanBeHiddenAndReturnToTheirLane()
    {
        List<Commit> commits = [CreateCommit(1), CreateCommit(2, 1), CreateCommit(3, 1), CreateCommit(4, 3)];
        var state = CreateState(commits, ("main", 2));
        var all = HistoryLayout.Create(state);
        var hidden = HistoryLayout.Create(state, all, new HistoryOptions { ShowUnreachable = false });
        Assert.Equal([Id(2), Id(1)], hidden.Nodes.Select(node => node.Commit.Id));
        var again = HistoryLayout.Create(state, hidden);
        Assert.Equal(all.Nodes.Select(node => node.Lane), again.Nodes.Select(node => node.Lane));
    }

    [Fact]
    public void StashIsASingleNode()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Commit("One");
        for (var i = 0; i < 2; i++)
        {
            repository.Write("file.txt", $"stashed {i}\n");
            repository.Write("untracked.txt", $"{i}\n");
            repository.Git("stash", "push", "-q", "--include-untracked");
        }
        var state = GitRepositoryReader.Open(repository.Root).ReadState();
        Assert.Equal(7, state.Commits.Count);
        var layout = HistoryLayout.Create(state);
        AssertValid(layout);
        Assert.Equal(3, layout.Nodes.Length);
        Assert.Equal(state.Stashes, layout.Nodes.Where(node => node.Kind == CommitNodeKind.Stash).Select(node => node.Commit.Id));
        Assert.All(layout.Edges, edge => Assert.Equal(state.Head.Target, edge.ParentId));
        Assert.Equal(2, layout.Edges.Length);
    }

    [Fact]
    public void LimitHidesOldestCommits()
    {
        var commits = Enumerable.Range(0, 3000).Select(i => i == 0 ? CreateCommit(0) : CreateCommit(i, i - 1));
        var layout = HistoryLayout.Create(CreateState(commits, ("main", 2999)));
        Assert.Equal(2000, layout.Nodes.Length);
        Assert.Equal(1000, layout.HiddenCount);
        Assert.Equal(Id(2999), layout.Nodes[0].Commit.Id);
        Assert.Null(Assert.Single(layout.Edges, edge => edge.Child.Row == 1999).Parent);
    }

    [Fact]
    public void LayoutOfThousandCommitsIsFast()
    {
        var random = new Random(1);
        var commits = new List<Commit> { CreateCommit(0) };
        for (var i = 1; i < 2000; i++) commits.Add(random.Next(5) == 0 && i > 20 ? CreateCommit(i, i - 1, i - random.Next(2, 20)) : CreateCommit(i, Math.Max(0, i - random.Next(1, 4))));
        var state = CreateState(commits, ("main", 1999));
        HistoryLayout.Create(state);
        var time = Stopwatch.StartNew();
        var layout = HistoryLayout.Create(state);
        output.WriteLine($"2000 commits, {layout.LaneCount} lanes: {time.ElapsedMilliseconds} ms");
        AssertValid(layout);
        Assert.True(time.ElapsedMilliseconds < 1000);
    }

    private static void AssertValid(ObjectLayout layout, HistoryLayout history)
    {
        Assert.Equal(history.Nodes.Length, layout.CommitPositions.Length);
        for (var i = 1; i < layout.CommitPositions.Length; i++) Assert.True(layout.CommitPositions[i] >= layout.CommitPositions[i - 1] + 1);
        Assert.Equal(layout.Nodes.Length, layout.Nodes.Select(node => (node.Column, node.Y)).Distinct().Count());
        Assert.Equal(layout.Nodes.Length, layout.Nodes.Select(node => (node.Id, node.Kind, node.Text)).Distinct().Count());
        Assert.Equal(layout.Edges.Length, layout.Edges.Select(edge => (edge.Commit, edge.Source, edge.Y)).Distinct().Count());
        foreach (var edge in layout.Edges)
        {
            if (edge.Source is { } source) Assert.True(source.Column < edge.Target.Column);
            if (edge.Commit is { } commit) Assert.Equal(layout.CommitPositions[commit.Row], edge.Y);
        }
    }

    [Fact]
    public void ObjectsOfSeveralCommitsAreShared()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Write("src/deep/a.txt", "same\n");
        repository.Write("src/b.txt", "same\n");
        var first = ObjectId.Parse(repository.Commit("One", "readme.md"));
        repository.Git("add", ".");
        repository.Git("commit", "-q", "-m", "Two");
        var second = ObjectId.Parse(repository.Git("rev-parse", "HEAD"));
        var empty = ObjectId.Parse(repository.Commit("Three", "c.txt"));

        var reader = GitRepositoryReader.Open(repository.Root);
        var state = reader.ReadState();
        var history = HistoryLayout.Create(state);
        var collapsed = ObjectLayout.Create(history, new ObjectSelection(), reader.ReadTree);
        AssertValid(collapsed, history);
        Assert.Equal([0, 1, 2], collapsed.CommitPositions);
        Assert.Empty(collapsed.Nodes);

        var selection = new ObjectSelection { Commits = [first, second, empty] };
        var layout = ObjectLayout.Create(history, selection, reader.ReadTree);
        AssertValid(layout, history);
        var source = Assert.Single(layout.Edges, edge => edge.Name == "src" && edge.Source!.Column == 0 && edge.Y < layout.CommitPositions[1]).Target;
        Assert.Equal(2, layout.Edges.Count(edge => edge.Target == source));

        // Expand all trees that become visible.
        while (layout.Nodes.Where(node => node.Kind == ObjectNodeKind.Tree && !node.IsExpanded).Select(node => node.Id!.Value).ToList() is { Count: > 0 } trees)
        {
            selection = selection with { ExpandedTrees = selection.ExpandedTrees.Union(trees) };
            layout = ObjectLayout.Create(history, selection, reader.ReadTree);
            AssertValid(layout, history);
        }
        // Two files with the same content are one blob with two differently named edges.
        var same = layout.Edges.Where(edge => edge.Name is "a.txt" or "b.txt").ToList();
        Assert.Equal(2, same.Count);
        Assert.Same(same[0].Target, same[1].Target);
    }

    [Fact]
    public void OverwrittenStagedBlobIsDangling()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Commit("One");
        foreach (var content in new[] { "first\n", "second\n" })
        {
            repository.Write("staged.txt", content);
            repository.Git("add", "staged.txt");
        }
        var reader = GitRepositoryReader.Open(repository.Root);
        var state = reader.ReadState();
        var history = HistoryLayout.Create(state);
        var layout = ObjectLayout.Create(history, new ObjectSelection { Index = IndexSummary.Create(state.Index!.Value, IndexContent.Create(state, reader.ReadTree)!, isExpanded: false), Dangling = reader.FindDanglingObjects(state) }, reader.ReadTree);
        AssertValid(layout, history);
        var current = Assert.Single(layout.Edges, edge => edge.Name == "staged.txt").Target;
        var old = Assert.Single(layout.Nodes, node => node.IsDangling);
        Assert.Equal("second\n"u8.ToArray(), reader.ReadObject(current.Id!.Value)!.Value.Data);
        Assert.Equal("first\n"u8.ToArray(), reader.ReadObject(old.Id!.Value)!.Value.Data);
        Assert.DoesNotContain(layout.Edges, edge => edge.Target == old);
        Assert.Equal("1 unchanged file", Assert.Single(layout.Nodes, node => node.Kind == ObjectNodeKind.Summary).Text);
    }

    [Fact]
    public void IndexShowsChangesAndCountsTheRest()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        for (var i = 0; i < 40; i++) repository.Write($"src/{i:00}.txt", $"{i}\n");
        repository.Git("add", ".");
        repository.Git("commit", "-q", "-m", "Many");
        var head = ObjectId.Parse(repository.Git("rev-parse", "HEAD"));
        var reader = GitRepositoryReader.Open(repository.Root);

        var summary = Read();
        Assert.Empty(summary.Entries);
        Assert.Equal(["40 unchanged files"], summary.Summaries);
        Assert.Equal(40, Read(isExpanded: true).Entries.Length);

        repository.Write("src/05.txt", "changed\n");
        repository.Git("add", ".");
        repository.Git("rm", "-q", "src/06.txt");
        summary = Read();
        Assert.Equal(["src/05.txt"], summary.Entries.Select(entry => entry.Name));
        Assert.Equal(["38 unchanged files"], summary.Summaries);

        // The index must not move the commits, and unchanged files are the same blobs as in the commit.
        var state = reader.ReadState();
        var history = HistoryLayout.Create(state);
        var layout = ObjectLayout.Create(history, new ObjectSelection { Commits = [head], Index = Read(isExpanded: true) }, reader.ReadTree);
        AssertValid(layout, history);
        Assert.Equal([0], layout.CommitPositions);
        var index = layout.Nodes.Single(node => node.Kind == ObjectNodeKind.Index);
        Assert.True(index.Y >= 1 && index.CanToggle && index.IsExpanded);

        for (var i = 0; i < 40; i++) repository.Write($"src/{i:00}.txt", $"all {i}\n");
        repository.Git("add", ".");
        Assert.Equal(["20 more staged files"], Read().Summaries);

        repository.Git("commit", "-q", "-m", "All");
        repository.Git("switch", "-q", "-c", "other");
        repository.Commit("Other", "src/01.txt");
        repository.Git("switch", "-q", "main");
        repository.Commit("Main", "src/01.txt");
        repository.GitMayFail("merge", "-q", "other");
        Assert.Equal(["src/01.txt (base)", "src/01.txt (ours)", "src/01.txt (theirs)"], Read().Entries.Select(entry => entry.Name));

        IndexSummary Read(bool isExpanded = false)
        {
            var current = reader.ReadState();
            return IndexSummary.Create(current.Index!.Value, IndexContent.Create(current, reader.ReadTree)!, isExpanded);
        }
    }

    [Fact]
    public void PinnedCommitsAreComparedAndTagsLeadToTheirCommit()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Write("docs/same.txt", "same\n");
        repository.Git("add", ".");
        var first = ObjectId.Parse(repository.Commit("One", "src/a.txt", "old\n"));
        var second = ObjectId.Parse(repository.Commit("Two", "src/a.txt", "new\n"));
        var tag = ObjectId.Parse(repository.Git("tag", "-a", "v1", "-m", "Version") + repository.Git("rev-parse", "v1"));
        repository.Commit("Three", "other.txt");
        var reader = GitRepositoryReader.Open(repository.Root);
        var history = HistoryLayout.Create(reader.ReadState());
        var selection = new ObjectSelection
        {
            Commits = [first, second], ComparedCommits = [first, second], CollapsedTrees = [], Tags = new[] { tag }.ToLookup(_ => second)
        };
        var layout = ObjectLayout.Create(history, selection, reader.ReadTree);
        AssertValid(layout, history);
        Assert.Equal([ObjectUse.OnlyNewer, ObjectUse.OnlyOlder], layout.Edges.Where(edge => edge.Name == "a.txt").Select(edge => edge.Target.Use));
        Assert.Equal([ObjectUse.OnlyNewer, ObjectUse.OnlyOlder], layout.Edges.Where(edge => edge.Commit is not null).Select(edge => edge.Target.Use));
        Assert.Equal(ObjectUse.Both, layout.Edges.Single(edge => edge.Name == "same.txt").Target.Use);
        var edge = Assert.Single(layout.Tags);
        Assert.Equal((tag, second), (edge.Tag.Id!.Value, edge.Commit.Commit.Id));

        // Below the history the commits keep their distances.
        var below = ObjectLayout.Create(history, selection with { AreBelowHistory = true, ComparedCommits = [first] }, reader.ReadTree);
        Assert.Equal([0, 1, 2], below.CommitPositions);
        Assert.Equal(0, below.Nodes.Min(node => node.Y));
        Assert.All(below.Nodes, node => Assert.Equal(ObjectUse.Unknown, node.Use));
        Assert.Equal(below.Nodes.Length, below.Nodes.Select(node => (node.Column, node.Y)).Distinct().Count());

        // A single tree can be collapsed if all others are expanded.
        var docs = layout.Edges.First(item => item.Name == "docs").Target.Id!.Value;
        Assert.DoesNotContain(ObjectLayout.Create(history, selection with { CollapsedTrees = [docs] }, reader.ReadTree).Edges, item => item.Name == "same.txt");
    }

    [Fact]
    public void DanglingObjectsAreLimited()
    {
        var objects = Enumerable.Range(1, 80).ToImmutableDictionary(i => ObjectId.Parse(i.ToString("x40")), _ => ObjectType.Blob);
        var layout = ObjectLayout.Create(HistoryLayout.Create(CreateEmptyState()), new ObjectSelection { Dangling = objects }, _ => null);
        Assert.Equal((ObjectLayout.MaxDangling, 80 - ObjectLayout.MaxDangling), (layout.Nodes.Length, layout.HiddenDangling));
    }

    private static RepositoryState CreateEmptyState()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        return GitRepositoryReader.Open(repository.Root).ReadState();
    }
}
