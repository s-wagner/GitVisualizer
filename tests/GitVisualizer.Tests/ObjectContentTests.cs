using System.Text;
using GitVisualizer.Core;
using GitVisualizer.Git;

namespace GitVisualizer.Tests;

public class ObjectContentTests
{
    [Fact]
    public void RecognizesTextAndBinaryData()
    {
        Assert.Equal((ContentKind.Text, "Ümläut\n", 9L), Read("Ümläut\n"u8.ToArray()));
        Assert.Equal((ContentKind.Text, "bom", 6L), Read([0xEF, 0xBB, 0xBF, .. "bom"u8]));
        Assert.Equal((ContentKind.Text, "", 0L), Read([]));
        Assert.Equal((ContentKind.Utf16Text, "ü\n", 6L), Read([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("ü\n")]));
        Assert.Equal((ContentKind.Binary, null, 3L), Read([1, 0, 2]));
        // Invalid characters are replaced.
        Assert.Equal((ContentKind.Text, "a\uFFFDb", 3L), Read([(byte)'a', 0xFF, (byte)'b']));

        static (ContentKind, string?, long) Read(byte[] data) => ObjectContent.Create(ObjectType.Blob, data) is var content ? (content.Kind, content.Text, content.Size) : default;
    }

    [Theory]
    [InlineData("x")]
    [InlineData("ü")]
    [InlineData("€")]
    [InlineData("😀")]
    public void LongTextsAreCutOffBetweenCharacters(string character)
    {
        for (var offset = 0; offset < 4; offset++)
        {
            var data = Encoding.UTF8.GetBytes(new string('a', offset) + string.Concat(Enumerable.Repeat(character, ObjectContent.MaxTextSize + 1)));
            var content = ObjectContent.Create(ObjectType.Blob, data);
            Assert.True(content.IsShortened);
            Assert.Equal(data.Length, content.Size);
            Assert.DoesNotContain('\uFFFD', content.Text!);
            Assert.InRange(Encoding.UTF8.GetByteCount(content.Text!), ObjectContent.MaxTextSize - 8, ObjectContent.MaxTextSize);
        }
    }

    [Fact]
    public void ReadsAllTypesLikeGit()
    {
        using var repository = TestRepository.Create(GitExecutable.All[0]);
        repository.Write("folder/b.txt", "b\n");
        repository.Git("add", ".");
        repository.Commit("One", "a.txt", "a\n");
        repository.Git("tag", "-a", "v1", "-m", "Version");
        var reader = GitRepositoryReader.Open(repository.Root);
        foreach (var name in new[] { "HEAD", "HEAD:", "HEAD:a.txt", "v1" })
        {
            var id = repository.Git("rev-parse", name);
            var content = reader.ReadContent(ObjectId.Parse(id))!;
            Assert.Equal(repository.Git("cat-file", "-t", id), content.Type.ToString().ToLowerInvariant());
            Assert.Equal(repository.Git("cat-file", "-s", id), content.Size.ToString());
            if (content.Type != ObjectType.Tree) Assert.Equal(repository.Git("cat-file", "-p", id), content.Text!.TrimEnd('\n'));
            else Assert.Equal(repository.Git("ls-tree", "--abbrev=7", id).Replace('\t', ' '), content.Text);
        }
        Assert.Null(reader.ReadContent(ObjectId.Parse(new string('1', 40))));
    }
}
