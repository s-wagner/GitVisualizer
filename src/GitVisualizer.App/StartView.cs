using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GitVisualizer.App;

/// <summary>Displayed until a repository is opened.</summary>
public sealed class StartView : UserControl
{
    internal static readonly string Commands = string.Join(Environment.NewLine,
        "git init my-repo", "cd my-repo", "echo \"My first file\" > notes.txt", "git add notes.txt", "git commit -m \"First commit\"");

    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    public StartView()
    {
        var copy = new Button { Content = "Copy", FontSize = 12, Padding = new Thickness(8, 2) };
        copy.Click += (_, _) => CopyRequested?.Invoke(Commands);
        var open = new Button { Content = "Open a repository..." };
        open.Click += (_, _) => OpenRequested?.Invoke();
        Content = new ScrollViewer
        {
            Background = Palette.Background,
            Content = new StackPanel
            {
                Margin = new Thickness(24, 18), Spacing = 10, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left,
                Children =
                {
                    new TextBlock { Text = "See what Git does", FontSize = 22, FontWeight = FontWeight.SemiBold },
                    CreateText("Open the folder of a Git repository and then work with Git in a terminal beside this window. "
                        + "Every commit, branch and staged file appears here immediately. GitVisualizer only reads and never changes anything."),
                    open,
                    CreateText("You can also drop a folder here, enter its path above or choose one of the repositories you opened before."),
                    new TextBlock { Text = "No repository yet?", FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 0) },
                    CreateText("Create one to practice by running these commands in a terminal. Git has to be installed for this, GitVisualizer itself does not need it."),
                    new Border
                    {
                        Background = Palette.Panel, BorderBrush = Palette.Border, BorderThickness = new Thickness(1), Padding = new Thickness(10, 8),
                        Child = new SelectableTextBlock { Text = Commands, FontFamily = CodeFont, TextWrapping = TextWrapping.Wrap }
                    },
                    copy,
                    CreateText("Open the folder my-repo here after the first command, so you can watch the effect of the others. "
                        + "If Git asks who you are, set your name and e-mail address with the commands it suggests.")
                }
            }
        };
    }

    public event Action? OpenRequested;

    public event Action<string>? CopyRequested;

    private static TextBlock CreateText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
