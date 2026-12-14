using GitVisualizer.App;

namespace GitVisualizer.Tests;

[Collection(nameof(TimingCollection))]
public class SessionTests
{
    [Fact]
    public async Task FastChangesAreAppliedInOrder()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Commit("One");
        await using var session = RepositorySession.Open(repository.Root);
        GraphContent? last = null;
        session.ContentChanged += content => Volatile.Write(ref last, content);
        session.Start();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref last) is not null, TimeSpan.FromSeconds(20)));

        for (var i = 0; i < 2000; i++)
        {
            var showIndex = i % 2 == 0;
            await Task.WhenAll(
                session.SetObjectOptionsAsync(new ObjectOptions(ShowIndex: !showIndex)),
                session.SetObjectOptionsAsync(new ObjectOptions(ShowIndex: showIndex)));
            Assert.Equal(showIndex, !Volatile.Read(ref last)!.Objects.Nodes.IsEmpty);
        }
    }
}
