using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using GitVisualizer.Core;

namespace GitVisualizer.App;

public enum AnimationSpeed { Off, Slow, Normal, Fast }

/// <summary>System means that the setting of the operating system is used.</summary>
public enum ColorTheme { System, Light, Dark }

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

    /// <summary>Explains every selected element.</summary>
    public bool ShowExplanations { get; init; } = true;

    /// <summary>Keeps the window in front of others.</summary>
    public bool IsTopmost { get; init; }

    public ColorTheme Theme { get; init; }

    /// <summary>Size of the user interface in percent, one of <see cref="Scales"/>.</summary>
    public int Scale { get; init; } = 100;

    public static readonly ImmutableArray<int> Scales = [100, 125, 150, 175, 200, 250];

    public AnimationSpeed Animation { get; init; } = AnimationSpeed.Normal;
    public ImmutableHashSet<RefKind> HiddenRefs { get; init; } = [];
}

/// <summary>Size of the window and its parts, independent of the scale of the user interface.</summary>
/// <param name="DetailsWidth">Width of the details.</param>
/// <param name="FilesShare">Height of index and last commit relative to the graph.</param>
/// <param name="EventsShare">Height of the events relative to the graph.</param>
public sealed record WindowLayout(
    double Width = 1200, double Height = 760, bool IsMaximized = false, double DetailsWidth = 340, double FilesShare = 0.34, double EventsShare = 0.25);

public sealed record AppSettings
{
    public const int MaxRecentRepositories = 20;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Root directories, the latest first.</summary>
    public ImmutableArray<string> RecentRepositories { get; init; } = [];

    public ViewOptions View { get; init; } = new();

    public WindowLayout Window { get; init; } = new();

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
        var window = Get<JsonObject>(root, "window");
        var defaults = new ViewOptions();
        var defaultWindow = new WindowLayout();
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
                ShowExplanations = GetBool(view, "showExplanations", defaults.ShowExplanations),
                IsTopmost = GetBool(view, "topmost", defaults.IsTopmost),
                Theme = GetEnum(view, "theme", defaults.Theme),
                Scale = ViewOptions.Scales.Contains((int)GetNumber(view, "scale", 0, 100, 250)) ? (int)GetNumber(view, "scale", 0, 100, 250) : defaults.Scale,
                Animation = GetEnum(view, "animation", defaults.Animation),
                HiddenRefs = [.. GetStrings(view, "hiddenRefs").Where(name => Enum.IsDefined(typeof(RefKind), name)).Select(Enum.Parse<RefKind>)]
            },
            Window = new WindowLayout(
                GetNumber(window, "width", defaultWindow.Width, 480, 20_000),
                GetNumber(window, "height", defaultWindow.Height, 320, 20_000),
                GetBool(window, "maximized", defaultWindow.IsMaximized),
                GetNumber(window, "detailsWidth", defaultWindow.DetailsWidth, 50, 10_000),
                GetNumber(window, "filesShare", defaultWindow.FilesShare, 0.02, 50),
                GetNumber(window, "eventsShare", defaultWindow.EventsShare, 0.02, 50))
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

    private static double GetNumber(JsonObject? parent, string name, double defaultValue, double min, double max) =>
        Get<JsonValue>(parent, name) is { } value && value.TryGetValue<double>(out var result) && result >= min && result <= max ? result : defaultValue;

    private static T GetEnum<T>(JsonObject? parent, string name, T defaultValue) where T : struct, Enum =>
        GetString(Get<JsonValue>(parent, name)) is { } text && Enum.IsDefined(typeof(T), text) ? Enum.Parse<T>(text) : defaultValue;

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
                ["showExplanations"] = settings.View.ShowExplanations,
                ["topmost"] = settings.View.IsTopmost,
                ["theme"] = settings.View.Theme.ToString(),
                ["scale"] = settings.View.Scale,
                ["animation"] = settings.View.Animation.ToString(),
                ["hiddenRefs"] = new JsonArray([.. settings.View.HiddenRefs.Order().Select(kind => (JsonNode)kind.ToString())])
            },
            ["window"] = new JsonObject
            {
                ["width"] = Math.Round(settings.Window.Width),
                ["height"] = Math.Round(settings.Window.Height),
                ["maximized"] = settings.Window.IsMaximized,
                ["detailsWidth"] = Math.Round(settings.Window.DetailsWidth),
                ["filesShare"] = Math.Round(settings.Window.FilesShare, 3),
                ["eventsShare"] = Math.Round(settings.Window.EventsShare, 3)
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
