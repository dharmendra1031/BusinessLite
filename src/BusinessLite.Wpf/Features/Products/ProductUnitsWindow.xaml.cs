using System.Globalization;
using System.Windows;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// The dialog owns only display/input; the workspace owns authorization and persistence.
internal sealed partial class ProductUnitsWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly StagedProduct product;
    private bool busy;
    private bool loaded;

    internal bool Changed { get; private set; }
    internal bool AccessDenied { get; private set; }

    internal ProductUnitsWindow(DevelopmentWorkspace workspace, StagedProduct product)
    {
        this.workspace = workspace;
        this.product = product;
        InitializeComponent();
        heading.Text = product.Name + " • Base: " + product.BaseUnitCode;
        editActions.IsEnabled = false;
        Loaded += LoadUnits;
        Closing += (_, args) => { if (busy) args.Cancel = true; };
    }

    private async void LoadUnits(object sender, RoutedEventArgs args)
    {
        if (loaded || busy) return;
        SetBusy(true);
        try
        {
            var result = await workspace.LoadProductUnitsAsync(product.Id);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (result.Succeeded && result.Value is { } data)
            {
                unitGrid.ItemsSource = data.Active;
                unitChoice.ItemsSource = data.Available.Where(u => u.Code != product.BaseUnitCode).ToArray();
                unitChoice.SelectedIndex = 0;
                loaded = true;
                message.Text = "Select an alternate row to replace or retire it.";
            }
            else
                message.Text = result.Message ?? "Units unavailable.";
        }
        finally { SetBusy(false); }
        if (AccessDenied) Close();
    }

    private async void AddClick(object sender, RoutedEventArgs args) => await ChangeAsync(false, false);
    private async void ReplaceClick(object sender, RoutedEventArgs args) => await ChangeAsync(true, false);
    private async void RetireClick(object sender, RoutedEventArgs args) => await ChangeAsync(true, true);
    private void CloseClick(object sender, RoutedEventArgs args) => Close();

    private async Task ChangeAsync(bool retireSelected, bool retireOnly)
    {
        if (busy || !loaded) return;
        long? retireId = null;
        if (retireSelected)
        {
            if (unitGrid.SelectedItem is not StagedProductUnit selected || selected.IsBase)
            {
                message.Text = "Select an alternate unit, not the base unit.";
                return;
            }
            retireId = selected.Id;
        }

        IReadOnlyList<AlternateUnitDraft> additions = Array.Empty<AlternateUnitDraft>();
        if (!retireOnly)
        {
            if (unitChoice.SelectedItem is not StandardUnit unit ||
                !long.TryParse(numerator.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long n) ||
                !long.TryParse(denominator.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long d) ||
                n < 1 || d < 1 || n > QuantityConversion.MaximumFactor || d > QuantityConversion.MaximumFactor)
            {
                message.Text = "Select a unit and enter positive whole-number conversion factors.";
                return;
            }
            additions = [new AlternateUnitDraft(unit.Code, n, d)];
        }

        if (retireSelected && MessageBox.Show(this,
                "Retire the selected unit? Its original identity and conversion will be preserved.",
                "Confirm unit change", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            var result = await workspace.ChangeProductUnitsAsync(product, additions, retireId);
            Changed = result.Succeeded;
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            message.Text = result.Message ?? "Unit changes saved.";
            if (result.Error == ProductOperationError.Unavailable)
                loaded = false; // Do not retry a stale or unconfirmed operation.
        }
        finally { SetBusy(false); }
        if (Changed || AccessDenied) Close();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        editActions.IsEnabled = loaded && !value;
        closeButton.IsEnabled = !value;
        unitChoice.IsEnabled = !value;
        numerator.IsEnabled = !value;
        denominator.IsEnabled = !value;
        unitGrid.IsEnabled = !value;
    }
}
