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
        heading.Text = ShopUi.Text("Your shops", "आपकी दुकानें");
        description.Text = ShopUi.Text("Choose the shop you want to open.", "जिस दुकान में काम करना है, उसे चुनें।");
        shopLabel.Text = ShopUi.Text("Shop and location", "दुकान और जगह");
        System.Windows.Automation.AutomationProperties.SetName(BusinessSelector, shopLabel.Text);
        BusinessSelector.ItemsSource = businesses;
        BusinessSelector.SelectedIndex = businesses.Count == 0 ? -1 : 0;
        Width = NativeLayout.FitWidth(body, 440);
        body.Children.Add(this);
    }
}
