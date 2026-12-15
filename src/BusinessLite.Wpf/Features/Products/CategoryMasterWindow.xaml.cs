using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class CategoryMasterWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private IReadOnlyList<CategoryMasterRow> rows = [];
    private CategoryMasterRow? editing;
    private int depth = 1;
    private bool busy, binding;
    internal bool AccessDenied { get; private set; }
    internal bool Changed { get; private set; }

    internal CategoryMasterWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        query.TextChanged += (_, _) => { if (!busy) Filter(); };
        Loaded += async (_, _) => await ReadAsync();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        SetBusy(true);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        levels.IsEnabled = query.IsEnabled = grid.IsEnabled = name.IsEnabled = active.IsEnabled =
            newButton.IsEnabled = saveButton.IsEnabled = refreshButton.IsEnabled = closeButton.IsEnabled = !value;
        parentChoice.IsEnabled = !value && editing is null;
        photoButton.IsEnabled = !value && editing is not null;
        if (!value && AccessDenied) Close();
    }

    private async Task ReadAsync()
    {
        SetBusy(true);
        try
        {
            var result = await workspace.ReadCategoryMasterAsync(scope);
            if (!result.Succeeded)
            {
                AccessDenied = result.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
                status.Text = result.Message ?? "Category list unavailable.";
                rows = [];
                Filter();
                return;
            }
            rows = result.Value;
            Filter();
        }
        finally { SetBusy(false); }
    }

    private void Filter()
    {
        binding = true;
        try
        {
            grid.ItemsSource = rows.Where(r => r.Depth == depth &&
                r.Path.Contains(query.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            levelTitle.Text = depth switch
            {
                1 => ShopUi.Text("Groups", "मुख्य वर्ग"),
                2 => ShopUi.Text("Sub groups", "उपवर्ग"),
                _ => ShopUi.Text("Categories", "श्रेणियां")
            };
            ClearDraft();
        }
        finally { binding = false; }
    }

    private void ClearDraft()
    {
        editing = null;
        photoButton.IsEnabled = false;
        grid.SelectedItem = null;
        name.Clear();
        active.IsChecked = true;
        parentChoice.ItemsSource = rows.Where(r => r.Depth == depth - 1 && r.Active).ToArray();
        parentChoice.SelectedItem = null;
        parentLabel.Visibility = parentChoice.Visibility = depth == 1 ? Visibility.Collapsed : Visibility.Visible;
        parentChoice.IsEnabled = !busy;
    }

    private void LevelClick(object sender, RoutedEventArgs e)
    {
        if (busy || sender is not Button { Tag: string tag } || !int.TryParse(tag, out int chosen)) return;
        depth = chosen;
        query.Clear();
        Filter();
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (binding || busy || grid.SelectedItem is not CategoryMasterRow row) return;
        editing = row;
        photoButton.IsEnabled = true;
        name.Text = row.Name;
        active.IsChecked = row.Active;
        parentChoice.ItemsSource = rows.Where(r => r.Id == row.ParentId).ToArray();
        parentChoice.SelectedIndex = parentChoice.Items.Count == 1 ? 0 : -1;
        parentChoice.IsEnabled = false;
    }

    private void NewClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        ClearDraft();
        name.Focus();
    }

    private async void RefreshClick(object sender, RoutedEventArgs e)
    {
        if (!busy) await ReadAsync();
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (string.IsNullOrWhiteSpace(name.Text))
        {
            status.Text = ShopUi.Text("Enter a name.", "नाम भरें।");
            name.Focus();
            return;
        }
        long? parentId = editing is not null ? editing.ParentId : (parentChoice.SelectedItem as CategoryMasterRow)?.Id;
        if (depth > 1 && !parentId.HasValue)
        {
            status.Text = ShopUi.Text("Select the parent first.", "पहले ऊपर का वर्ग चुनें।");
            return;
        }
        SetBusy(true);
        try
        {
            var result = await workspace.SaveCategoryMasterAsync(scope, editing, parentId, name.Text, active.IsChecked == true);
            if (!result.Succeeded)
            {
                AccessDenied = result.Error == BusinessLite.Core.Products.ProductOperationError.AccessDenied;
                status.Text = result.Message ?? "Category could not be saved.";
                return;
            }
            Changed = true;
            status.Text = ShopUi.Text("Saved.", "सेव हो गया।");
            await ReadAsync();
        }
        finally { SetBusy(false); }
    }

    private void PhotoClick(object sender, RoutedEventArgs e)
    {
        if (busy || editing is not { } row) return;
        var dialog = new MasterPhotoWindow(workspace, scope, MasterImageKind.Category, row.Id, row.Path) { Owner = this };
        dialog.ShowDialog();
        if (dialog.AccessDenied)
        {
            AccessDenied = true;
            Close();
        }
        Changed |= dialog.Changed;
    }

    private void CloseClick(object sender, RoutedEventArgs e) { if (!busy) Close(); }
}
