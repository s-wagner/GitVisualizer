using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;

namespace GitVisualizer.App;

/// <summary>Text with links to terms of the glossary, see <see cref="Explanations"/>.</summary>
internal sealed partial class RichText : TextBlock
{
    /// <param name="follow">Called with the term if the user clicks a link.</param>
    public RichText(string text, Action<string> follow)
    {
        TextWrapping = TextWrapping.Wrap;
        var position = 0;
        foreach (var (start, length, linkText, term) in FindLinks(text))
        {
            if (start > position) Inlines!.Add(new Run(text[position..start]));
            position = start + length;
            var link = CreateLink(linkText);
            link.Click += (_, _) => follow(term);
            Inlines!.Add(new InlineUIContainer(link) { BaselineAlignment = BaselineAlignment.TextBottom });
        }
        if (position < text.Length) Inlines!.Add(new Run(text[position..]));
        PlainText = LinkPattern().Replace(text, "$1");
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public string PlainText { get; }

    public static IEnumerable<(int Start, int Length, string Text, string Term)> FindLinks(string text) =>
        LinkPattern().Matches(text).Select(match => (match.Index, match.Length, match.Groups[1].Value, (match.Groups[2].Success ? match.Groups[2] : match.Groups[1]).Value));

    [GeneratedRegex(@"\[([^\]|]+)(?:\|([^\]]+))?\]")]
    private static partial Regex LinkPattern();

    public static Button CreateLink(string text) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextDecorations = Avalonia.Media.TextDecorations.Underline },
        Foreground = Palette.Accent,
        Background = Brushes.Transparent,
        Padding = default,
        MinHeight = 0,
        BorderThickness = default,
        Cursor = new Cursor(StandardCursorType.Hand)
    };
}
