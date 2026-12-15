using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// XAML owns the editor layout; the view model owns the product draft.
internal sealed partial class ProductEditorView : UserControl
{
    internal Button productSave { get; } = new() { Content = "Save product" };
    internal Button productCancel { get; } = new() { Content = "Cancel" };

    private ProductEditorViewModel ViewModel => (ProductEditorViewModel)DataContext;

    public ProductEditorView()
    {
        InitializeComponent();
    }

    internal ProductEditorView(Func<Task> save, Func<Task> cancel, Action<Exception> onError)
        : this()
    {
        var viewModel = new ProductEditorViewModel(save, cancel, onError);
        DataContext = viewModel;

        // The persistent footer is outside this UserControl.
        productSave.DataContext = viewModel;
        productCancel.DataContext = viewModel;
        productSave.SetBinding(Button.CommandProperty, new Binding(nameof(ProductEditorViewModel.SaveCommand)));
        productCancel.SetBinding(Button.CommandProperty, new Binding(nameof(ProductEditorViewModel.CancelCommand)));
        PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat || Keyboard.Modifiers != ModifierKeys.Control || e.Key != Key.S) return;
            e.Handled = true;
            if (productSave.Command.CanExecute(null)) productSave.Command.Execute(null);
        };
    }

    internal StagedProduct? EditingProduct => ViewModel.EditingProduct;

    internal void Render(StackPanel body, StagedProduct? row, string currency, bool allowInventory)
    {
        ViewModel.Begin(row, allowInventory);

        bool creating = row is null;
        identification.IsExpanded = false;
        identityCard.Visibility = creating ? Visibility.Visible : Visibility.Collapsed;
        productTrack.Visibility = creating && allowInventory ? Visibility.Visible : Visibility.Collapsed;
        priceHint.Visibility = creating ? Visibility.Visible : Visibility.Collapsed;
        pricingTitle.Text = creating ? "Pricing & inventory" : "Selling price";
        pricingDescription.Text = row is null
            ? "Selling price is for one base unit."
            : row.Name + " • " + row.BaseUnitCode;
        priceLabel.Text = row is null
            ? $"Selling price ({currency}, optional)"
            : $"Price per {row.BaseUnitCode} ({currency}, optional)";
        AutomationProperties.SetName(productPrice, priceLabel.Text);
        productPrice.MaxWidth = creating ? 294 : 500;

        ResizeFor(body);
        body.Children.Add(this);
    }

    internal void ResizeFor(StackPanel body)
    {
        double available = NativeLayout.FitWidth(body, 1000);
        double cardWidth = available >= 620 ? (available - 24) / 2 : Math.Min(available, 460);
        identityCard.Width = cardWidth;
        pricingCard.Width = EditingProduct is null ? cardWidth : Math.Min(available, 550);
    }

    internal void Reset()
    {
        ViewModel.Reset();
        productTrack.Visibility = Visibility.Collapsed;
    }

    internal ProductDraftValidation ValidateDraft() => ViewModel.ValidateDraft();
    internal NewStagedProduct? CreateInput(long? pricePaise) => ViewModel.CreateInput(pricePaise);

    internal Control FieldFor(ProductField field)
    {
        if (field == ProductField.Barcode) identification.IsExpanded = true;
        return field switch
        {
            ProductField.Name => productName,
            ProductField.Unit => productUnit,
            ProductField.Barcode => productBarcode,
            _ => productPrice
        };
    }
}
