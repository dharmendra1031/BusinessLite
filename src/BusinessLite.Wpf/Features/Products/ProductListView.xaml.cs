using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// The XAML view owns its visual tree; the feature supplies commands and state.
internal sealed partial class ProductListView : UserControl
{
    // These two buttons remain in the shared persistent action footer.
    internal Button productAdd { get; } = new() { Content = "New product" };
    internal Button productEdit { get; } = new() { Content = "Edit selling price" };

    private ProductListViewModel ViewModel => (ProductListViewModel)DataContext;

    public ProductListView()
    {
        InitializeComponent();
    }

    internal ProductListView(Action add, Action edit, Func<Task> search, Action<Exception> onError)
        : this()
    {
        var viewModel = new ProductListViewModel(add, edit, search, onError);
        DataContext = viewModel;
        // Footer buttons live outside this UserControl and need an explicit data context.
        productAdd.DataContext = viewModel;
        productEdit.DataContext = viewModel;
        productAdd.SetBinding(Button.CommandProperty, new System.Windows.Data.Binding(nameof(ProductListViewModel.AddCommand)));
        productEdit.SetBinding(Button.CommandProperty, new System.Windows.Data.Binding(nameof(ProductListViewModel.EditCommand)));
        productGrid.MouseDoubleClick += (_, _) =>
        {
            if (SelectedProduct is not null && productEdit.Command.CanExecute(null)) productEdit.Command.Execute(null);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat) return;
            if (PageElements.HandleSearchShortcut(e, productSearch)) return;
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
            {
                e.Handled = true;
                if (productAdd.Command.CanExecute(null)) productAdd.Command.Execute(null);
            }
            else if (e.Key == Key.Enter && productGrid.IsKeyboardFocusWithin && SelectedProduct is not null)
            {
                e.Handled = true;
                if (productEdit.Command.CanExecute(null)) productEdit.Command.Execute(null);
            }
        };
    }

    internal string SearchQuery => ViewModel.SearchQuery;

    internal void Render(StackPanel body)
    {
        Width = NativeLayout.FitWidth(body, 1200);
        // The existing application applies common button styling during initialization.
        productFind.Margin = new Thickness(6, 0, 0, 0);
        body.Children.Add(this);
    }

    internal StagedProduct? SelectedProduct => (productGrid.SelectedItem as ProductDisplay)?.Source;

    internal void Bind(IReadOnlyList<StagedProduct> rows)
    {
        ViewModel.ReplaceRows(rows);
        resultCount.Text = rows.Count == 0 ? "No matching products" :
            rows.Count == 100 ? "100 matches (limit)" : rows.Count + " products";
    }

    internal void ClearRows()
    {
        ViewModel.ClearRows();
        resultCount.Text = "0 products";
    }

    internal void Reset()
    {
        ViewModel.Reset();
        resultCount.Text = "0 products";
    }
}
