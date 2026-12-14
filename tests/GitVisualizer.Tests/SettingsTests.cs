using GitVisualizer.App;
using GitVisualizer.Core;

namespace GitVisualizer.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("gitvisualizer-settings-").FullName;
    private string StoreDirectory => Path.Combine(_directory, ".gitvisualizer");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void SettingsAreKept()
    {
        var settings = new AppSettings
        {
            RecentRepositories = ["/a/ümläut", "/b"],
            View = new ViewOptions { IsHorizontal = true, CollapseSections = true, ShowUnreachable = false, ShowDetails = false, ShowEvents = false, ShowIndex = false, ShowUnchanged = true, ShowEmail = true, Animation = AnimationSpeed.Slow, HiddenRefs = [RefKind.Tag, RefKind.Other],
                ShowExplanations = false, IsTopmost = true, Theme = ColorTheme.Dark, Scale = 150 },
            Window = new WindowLayout(900, 650, true, 280, 0.5, 0.125)
        };
        Assert.Null(new SettingsStore(StoreDirectory).Save(settings));
        var loaded = new SettingsStore(StoreDirectory).Load();
        Assert.Equal(settings.RecentRepositories, loaded.RecentRepositories);
        Assert.Equal(settings.View.HiddenRefs.Order(), loaded.View.HiddenRefs.Order());
        Assert.Equal(settings.View with { HiddenRefs = loaded.View.HiddenRefs }, loaded.View);
        Assert.Equal(settings.Window, loaded.Window);
        Assert.Single(Directory.GetFiles(StoreDirectory));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"view\": {\"horizontal\": true, \"horizontal\": false}}")]
    [InlineData("{\"recentRepositories\": 5, \"view\": \"text\"}")]
    [InlineData("{\"view\": {\"animation\": \"1\"}}")]
    [InlineData("{\"view\": {\"animation\": 1}}")]
    [InlineData("{\"view\": {\"scale\": 110, \"theme\": \"Blue\"}, \"window\": {\"width\": -5, \"height\": \"700\", \"detailsWidth\": 1e300, \"filesShare\": 0, \"eventsShare\": null}}")]
    [InlineData("{\"view\": {\"scale\": 1000, \"theme\": 2}, \"window\": []}")]
    [InlineData("{\"recentRepositories\": [1, null, \"\", {}], \"view\": {\"showUnreachable\": \"no\", \"hiddenRefs\": [\"Unknown\", 3, \"1\"]}}")]
    public void InvalidValuesAreReplaced(string content)
    {
        Directory.CreateDirectory(StoreDirectory);
        File.WriteAllText(Path.Combine(StoreDirectory, "settings.json"), content);
        var settings = new SettingsStore(StoreDirectory).Load();
        Assert.Empty(settings.RecentRepositories);
        Assert.Empty(settings.View.HiddenRefs);
        Assert.Equal(AnimationSpeed.Normal, settings.View.Animation);
        Assert.True(settings.View.ShowUnreachable);
        Assert.Equal((100, ColorTheme.System), (settings.View.Scale, settings.View.Theme));
        Assert.Equal(new WindowLayout(), settings.Window);
    }

    [Fact]
    public void ValidValuesSurviveInvalidOnes()
    {
        Directory.CreateDirectory(StoreDirectory);
        File.WriteAllText(Path.Combine(StoreDirectory, "settings.json"), "{\"recentRepositories\": [\"/a\", 7], \"view\": {\"horizontal\": true, \"showDetails\": 1}}");
        var settings = new SettingsStore(StoreDirectory).Load();
        Assert.Equal(["/a"], settings.RecentRepositories);
        Assert.True(settings.View.IsHorizontal);
        Assert.True(settings.View.ShowDetails);
    }

    [Fact]
    public void FailureIsReported()
    {
        File.WriteAllText(StoreDirectory, "A file instead of the directory");
        Assert.NotNull(new SettingsStore(StoreDirectory).Save(new AppSettings()));
    }

    [Fact]
    public void RecentRepositoriesAreLimitedAndUnique()
    {
        var settings = Enumerable.Range(0, 30).Aggregate(new AppSettings(), (current, i) => current.WithRecent($"/{i}"));
        Assert.Equal(20, settings.RecentRepositories.Length);
        settings = settings.WithRecent("/15");
        Assert.Equal(20, settings.RecentRepositories.Length);
        Assert.Equal("/15", settings.RecentRepositories[0]);
        Assert.DoesNotContain("/15", settings.WithoutRecent("/15").RecentRepositories);
    }
}
