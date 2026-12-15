using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Renders only an already authorized business snapshot.
internal sealed partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    internal DashboardView(OwnerBusinessPreview selected, Button billing, Button purchase, Button inventory,
        Button parties, Button products) : this()
    {
        DataContext = new DashboardViewModel(selected);
        bool completed = selected.InstallationSetupComplete && selected.BusinessSetupComplete;
        dailyTitle.Text = ShopUi.Text("Daily work", "रोज का काम");
        dailyDescription.Text = ShopUi.Text("Choose what you want to do.", "जो काम करना है, उसका बटन दबाएं।");
        technicalIdentity.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
        modulesCard.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
        if (selected.Modules.HasFlag(ShopModules.Billing))
            AddAction(completed ? "New bill" : "Billing preview", completed ? "नया बिल" : "बिल का अभ्यास", "\uE7BF", billing, true);
        if (selected.Modules.HasFlag(ShopModules.Purchase))
            AddAction("New purchase", "माल खरीदें", "\uE7B8", purchase, completed);
        if (selected.Modules.HasFlag(ShopModules.Inventory))
            AddAction("View stock", "बचा हुआ माल", "\uE7B8", inventory, completed);
        AddAction("Products", "सामान", "\uE8B7", products, true);
        if ((selected.Modules & (ShopModules.Customer | ShopModules.Supplier)) != 0)
            AddAction("Customers / suppliers", "ग्राहक / सप्लायर", "\uE716", parties, true);
    }

    private void AddAction(string label, string hindi, string glyph, Button source, bool enabled)
    {
        var action = new Button
        {
            Content = label,
            Style = (Style)FindResource("CommonPrimaryButton"),
            Margin = new Thickness(0, 0, 8, 8),
            IsEnabled = enabled
        };
        // Resolve the shared template from the view before attaching the button.
        action.Content = ShopUi.Text(label, hindi);
        action.Tag = glyph;
        action.ContentTemplate = (DataTemplate)FindResource("ShopActionTemplate");
        action.MinHeight = 56;
        action.MinWidth = 148;
        action.FontSize = 16;
        System.Windows.Automation.AutomationProperties.SetName(action, (string)action.Content);
        if (source.Command is not null)
        {
            action.Command = source.Command;
            action.CommandParameter = source.CommandParameter;
        }
        else
        {
            action.Click += (_, _) =>
            {
                if (source.IsEnabled) source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, source));
            };
        }
        quickActions.Children.Add(action);
    }

    internal void ResizeFor(StackPanel body)
    {
        double width = NativeLayout.FitWidth(body, 1100);
        businessCard.Width = quickCard.Width = modulesCard.Width = width;
    }
}
