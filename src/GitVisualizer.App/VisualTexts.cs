using Avalonia.Controls;

namespace GitVisualizer.App;

/// <summary>Collects what is written in a panel, which is used by tests.</summary>
internal static class VisualTexts
{
    public static IEnumerable<Control> GetControls(Control control) => control switch
    {
        Panel panel => panel.Children.SelectMany(GetControls),
        Border { Child: { } child } => GetControls(child),
        ContentControl { Content: Control content } => GetControls(content).Prepend(control),
        _ => [control]
    };

    public static IEnumerable<string> Get(Control control) => GetControls(control).Select(child => child switch
    {
        RichText rich => rich.PlainText,
        TextBlock text => text.Text,
        ContentControl { Content: string content } => content,
        _ => null
    }).OfType<string>();
}
