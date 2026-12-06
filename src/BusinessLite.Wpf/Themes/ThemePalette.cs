using System.Windows;
using System.Windows.Media;

namespace BusinessLite.Wpf;

internal static class ThemePalette
{
    private static readonly ResourceDictionary Resources = new()
    {
        Source = new Uri("/BusinessLite.Wpf;component/Themes/ThemeResources.xaml", UriKind.Relative)
    };

    internal static Brush Get(string key) => ((Brush)Resources[key + "Brush"]).Clone();
}
