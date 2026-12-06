using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class OwnerSelectionView : UserControl
{
    public OwnerSelectionView()
    {
        InitializeComponent();
    }

    internal void Render(StackPanel body, IReadOnlyList<OwnerBusinessPreview> businesses)
    {
        BusinessSelector.ItemsSource = businesses;
        BusinessSelector.SelectedIndex = businesses.Count == 0 ? -1 : 0;
        Width = NativeLayout.FitWidth(body, 440);
        body.Children.Add(this);
    }
}
