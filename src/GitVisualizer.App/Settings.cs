using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using GitVisualizer.Core;

namespace GitVisualizer.App;

public enum AnimationSpeed { Off, Slow, Normal, Fast }

/// <summary>Display options that are kept when another repository is opened.</summary>
public sealed record ViewOptions
{
    public bool IsHorizontal { get; init; }
    public bool CollapseSections { get; init; }
    public bool ShowUnreachable { get; init; } = true;
    public bool ShowDetails { get; init; } = true;
    public bool ShowEvents { get; init; } = true;

    /// <summary>Displays the index beside the last commit.</summary>
    public bool ShowIndex { get; init; } = true;

    /// <summary>The index also lists files that are the same as in the last commit.</summary>
    public bool ShowUnchanged { get; init; }
    public bool ShowEmail { get; init; }
    public AnimationSpeed Animation { get; init; } = AnimationSpeed.Normal;
    public ImmutableHashSet<RefKind> HiddenRefs { get; init; } = [];
}

public sealed record AppSettings
{
    public const int MaxRecentRepositories = 20;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Root directories, the latest first.</summary>
    public ImmutableArray<string> RecentRepositories { get; init; } = [];

    public ViewOptions View { get; init; } = new();

    public AppSettings WithRecent(string path) =>
        this with { RecentRepositories = [path, .. RecentRepositories.Where(other => !PathComparer.Equals(other, path)).Take(MaxRecentRepositories - 1)] };

    public AppSettings WithoutRecent(string path) =>
        this with { RecentRepositories = [.. RecentRepositories.Where(other => !PathComparer.Equals(other, path))] };
}

/// <summary>Keeps the settings in a JSON file. Missing or invalid values are replaced by default values.</summary>
public sealed class SettingsStore(string directory)
{
    private const string FileName = "settings.json";

    public static SettingsStore CreateDefault() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gitvisualizer"));

    public AppSettings Load()
    {
        JsonObject? root = null;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, FileName))) as JsonObject;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // There are no settings yet or they cannot be used.
        }
        var view = Get<JsonObject>(root, "view");
        var defaults = new ViewOptions();
        return new AppSettings
        {
            RecentRepositories = [.. GetStrings(root, "recentRepositories").Distinct().Take(AppSettings.MaxRecentRepositories)],
            View = new ViewOptions
            {
                IsHorizontal = GetBool(view, "horizontal", defaults.IsHorizontal),
                CollapseSections = GetBool(view, "collapseSections", defaults.CollapseSections),
                ShowUnreachable = GetBool(view, "showUnreachable", defaults.ShowUnreachable),
                ShowDetails = GetBool(view, "showDetails", defaults.ShowDetails),
                ShowEvents = GetBool(view, "showEvents", defaults.ShowEvents),
                ShowIndex = GetBool(view, "showIndex", defaults.ShowIndex),
                ShowUnchanged = GetBool(view, "showUnchanged", defaults.ShowUnchanged),
                ShowEmail = GetBool(view, "showEmail", defaults.ShowEmail),
                Animation = GetString(Get<JsonValue>(view, "animation")) is { } name && Enum.IsDefined(typeof(AnimationSpeed), name)
                    ? Enum.Parse<AnimationSpeed>(name) : defaults.Animation,
                HiddenRefs = [.. GetStrings(view, "hiddenRefs").Where(name => Enum.IsDefined(typeof(RefKind), name)).Select(Enum.Parse<RefKind>)]
            }
        };
    }

    private static T? Get<T>(JsonObject? parent, string name) where T : JsonNode
    {
        try
        {
            return parent?[name] as T;
        }
        catch (ArgumentException)
        {
            return null; // The object contains a name twice.
        }
    }

    private static bool GetBool(JsonObject? parent, string name, bool defaultValue) =>
        Get<JsonValue>(parent, name) is { } value && value.TryGetValue<bool>(out var result) ? result : defaultValue;

    private static string? GetString(JsonValue? value) => value is not null && value.TryGetValue<string>(out var text) ? text : null;

    private static IEnumerable<string> GetStrings(JsonObject? parent, string name) =>
        (Get<JsonArray>(parent, name) ?? []).OfType<JsonValue>().Select(GetString).Where(text => !string.IsNullOrWhiteSpace(text)).OfType<string>();

    /// <returns>The reason if saving is not possible, otherwise null.</returns>
    public string? Save(AppSettings settings)
    {
        var root = new JsonObject
        {
            ["recentRepositories"] = new JsonArray([.. settings.RecentRepositories.Select(path => (JsonNode)path)]),
            ["view"] = new JsonObject
            {
                ["horizontal"] = settings.View.IsHorizontal,
                ["collapseSections"] = settings.View.CollapseSections,
                ["showUnreachable"] = settings.View.ShowUnreachable,
                ["showDetails"] = settings.View.ShowDetails,
                ["showEvents"] = settings.View.ShowEvents,
                ["showIndex"] = settings.View.ShowIndex,
                ["showUnchanged"] = settings.View.ShowUnchanged,
                ["showEmail"] = settings.View.ShowEmail,
                ["animation"] = settings.View.Animation.ToString(),
                ["hiddenRefs"] = new JsonArray([.. settings.View.HiddenRefs.Order().Select(kind => (JsonNode)kind.ToString())])
            }
        };
        var file = Path.Combine(directory, FileName);
        var temporary = $"{file}.{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporary, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, file, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}
