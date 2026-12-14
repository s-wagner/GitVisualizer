using Avalonia.Media;

namespace GitVisualizer.App;

/// <summary>
/// All colors of the application. Every brush exists only once and changes its color with the theme,
/// so nothing that uses it has to be created again.
/// </summary>
public static class Palette
{
    private static readonly List<(SolidColorBrush Brush, Color Light, Color Dark)> Brushes = [];

    public static readonly IBrush Background = Create("#FFFFFF", "#0D1117");
    public static readonly IBrush Panel = Create("#F6F8FA", "#161B22");
    public static readonly IBrush Border = Create("#D0D7DE", "#3D444D");
    public static readonly IBrush Text = Create("#1F2328", "#E6EDF3");
    public static readonly IBrush PaleText = Create("#57606A", "#A8B0BA");

    /// <summary>Links, selected elements and remote-tracking branches.</summary>
    public static readonly IBrush Accent = Create("#0550AE", "#79C0FF");
    public static readonly IBrush Selection = Create("#DDEBFF", "#1B3350");
    public static readonly IBrush Ancestor = Create("#B6D4FE", "#2F5D8F");
    public static readonly IBrush Unreachable = Create("#AFB8C1", "#6B7580");

    /// <summary>Elements that have just changed.</summary>
    public static readonly IBrush Mark = Create("#E36209", "#FF9A3D");
    public static readonly IBrush MarkedRow = Create("#FFD8A8", "#4D2D0C");

    public static readonly IBrush NoticeText = Create("#7A2E00", "#FFC999");
    public static readonly IBrush NoticeFill = Create("#FFF1E5", "#3B2311");
    public static readonly IBrush NoticeBorder = Create("#BC4C00", "#DB8A4A");

    public static readonly IBrush BranchFill = Create("#D4EDDA", "#12402A");
    public static readonly IBrush BranchBorder = Create("#1A7F37", "#3FB950");
    public static readonly IBrush TagFill = Create("#FFF3C4", "#463A0C");
    public static readonly IBrush TagBorder = Create("#7D4E00", "#D9A62E");
    public static readonly IBrush StashFill = Create("#EADCF8", "#3A2557");
    public static readonly IBrush StashBorder = Create("#6639BA", "#B78EF0");
    public static readonly IBrush OtherFill = Create("#EAEEF2", "#262C36");
    public static readonly IBrush IndexFill = Create("#FFE8CC", "#4A3112");
    public static readonly IBrush TreeFill = Create("#DCE9F9", "#16324F");

    public static readonly IBrush Added = Create("#116329", "#56D364");
    public static readonly IBrush Modified = Create("#7D4E00", "#E3B341");
    public static readonly IBrush Deleted = Create("#A40E26", "#FF9B94");

    /// <summary>Based on the Okabe-Ito palette, which can be distinguished with common color vision deficiencies.</summary>
    public static readonly IBrush[] Lanes =
    [
        Create("#0072B2", "#4A9FE0"), Create("#D55E00", "#F0803C"), Create("#009E73", "#2DC295"), Create("#CC79A7", "#E08FBE"),
        Create("#B8860B", "#D9B13B"), Create("#3A9BD1", "#8CD0F5"), Create("#555555", "#A0A7AF")
    ];

    public static bool IsDark { get; private set; }

    private static SolidColorBrush Create(string light, string dark)
    {
        var brush = new SolidColorBrush(Color.Parse(light));
        Brushes.Add((brush, brush.Color, Color.Parse(dark)));
        return brush;
    }

    public static void SetTheme(bool isDark)
    {
        if (isDark == IsDark) return;
        IsDark = isDark;
        foreach (var (brush, light, dark) in Brushes) brush.Color = isDark ? dark : light;
    }
}
