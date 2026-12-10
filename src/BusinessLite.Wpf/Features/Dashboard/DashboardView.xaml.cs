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
        if (selected.Modules.HasFlag(ShopModules.Billing))
            AddAction(completed ? "New bill" : "Billing preview", billing, true);
        if (selected.Modules.HasFlag(ShopModules.Purchase))
            AddAction("New purchase", purchase, completed);
        if (selected.Modules.HasFlag(ShopModules.Inventory))
            AddAction("View stock", inventory, completed);
        AddAction("Products", products, true);
        if ((selected.Modules & (ShopModules.Customer | ShopModules.Supplier)) != 0)
            AddAction("Customers / suppliers", parties, true);
    }

    private void AddAction(string label, Button source, bool enabled)
    {
        var action = new Button
        {
            Content = label,
            Style = (Style)FindResource("CommonPrimaryButton"),
            Margin = new Thickness(0, 0, 8, 8),
            IsEnabled = enabled
        };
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
