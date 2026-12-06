using System.Windows;
using System.Windows.Controls;

namespace BusinessLite.Wpf;

// Detach reusable controls before clearing their previous logical parents.
internal static class PageLifecycle
{
    internal static void Clear(IEnumerable<FrameworkElement> reusable, Panel body, Panel navigation,
        Panel footer, Border footerFrame)
    {
        foreach (var item in reusable)
            if (item.Parent is Panel parent) parent.Children.Remove(item);
        body.Children.Clear();
        navigation.Children.Clear();
        footer.Children.Clear();
        footerFrame.Visibility = Visibility.Collapsed;
    }
}
