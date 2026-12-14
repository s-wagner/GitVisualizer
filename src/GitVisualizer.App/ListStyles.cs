using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Styling;

namespace GitVisualizer.App;

internal static class ListStyles
{
    /// <summary>Compact rows. The color of the selection allows to read all texts, which is not the case with the one of the theme.</summary>
    public static void Apply(ListBox list, Thickness padding)
    {
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(TemplatedControl.PaddingProperty, padding), new Setter(Layoutable.MinHeightProperty, 0.0) }
        });
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Palette.Selection) }
        });
    }
}
