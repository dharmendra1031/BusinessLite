using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BusinessLite.Core.Parties;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class PartyRegisterWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private PartyContact? selected;
    private int offset;
    private bool hasNext;
    private bool busy;
    private string appliedQuery = "";
    private bool appliedInactive;
    internal bool AccessDenied { get; private set; }

    internal PartyRegisterWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        InitializeComponent();
        businessLabel.Text = scope.BusinessName + " • " + scope.LocationName +
            (scope.InstallationSetupComplete && scope.BusinessSetupComplete ? " • Existing contacts" : " • Setup staging");
        Loaded += async (_, _) => { await LoadAsync(0); search.Focus(); };
        Closing += (_, args) => { if (busy) args.Cancel = true; };
        NewDraft();
    }

    private bool CanCustomer => scope.Modules.HasFlag(ShopModules.Customer);
    private bool CanSupplier => scope.Modules.HasFlag(ShopModules.Supplier);

    private void SetBusy(bool value)
    {
        busy = value;
        searchControls.IsEnabled = register.IsEnabled = editor.IsEnabled = !value;
        previous.IsEnabled = !value && offset > 0;
        next.IsEnabled = !value && hasNext;
    }

    private async Task LoadAsync(int target)
    {
        if (busy) return;
        SetBusy(true);
        try
        {
            var result = await workspace.SearchPartiesAsync(scope, appliedQuery, appliedInactive, target);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (!result.Succeeded)
            {
                message.Text = result.Message ?? "Contact register unavailable.";
                return;
            }
            offset = target;
            hasNext = result.Value.Count > 50;
            register.ItemsSource = result.Value.Take(50).Select(p => new PartyRow(p)).ToArray();
            pageLabel.Text = "Page " + (offset / 50 + 1);
            register.SelectedIndex = result.Value.Count > 0 ? 0 : -1;
            if (result.Value.Count == 0) NewDraft();
            message.Text = result.Value.Count == 0 ? "No contacts match this search." :
                "Select a contact or create a new one. Ownership cannot be granted here.";
        }
        finally
        {
            SetBusy(false);
            if (AccessDenied) Close();
        }
    }

    private void Fill(PartyContact? contact)
    {
        selected = contact;
        editorTitle.Text = contact is null ? "New contact" : "Edit contact";
        ownerLabel.Text = contact?.LinkedOwner == true
            ? contact.IsOwner ? "Owner • linked to local ownership" : "Historical owner link"
            : "Customer / supplier contact";
        contactName.Text = contact?.Name ?? "";
        phone.Text = contact?.Phone ?? "";
        email.Text = contact?.Email ?? "";
        address.Text = contact?.Address ?? "";
        additional.IsExpanded = email.Text.Length > 0 || address.Text.Length > 0;
        customer.IsChecked = contact is null ? CanCustomer && !CanSupplier :
            contact.TradingRole is PartyTradingRole.Customer or PartyTradingRole.Both;
        supplier.IsChecked = contact is null ? CanSupplier && !CanCustomer :
            contact.TradingRole is PartyTradingRole.Supplier or PartyTradingRole.Both;
        customer.IsEnabled = CanCustomer;
        supplier.IsEnabled = CanSupplier;
        active.IsChecked = contact?.LinkedOwner == true || contact?.Active != false;
        active.IsEnabled = contact?.LinkedOwner != true;
        save.IsEnabled = contact is not null || CanCustomer || CanSupplier;
        newParty.IsEnabled = CanCustomer || CanSupplier;
    }

    private void NewDraft()
    {
        register.SelectedIndex = -1;
        Fill(null);
    }

    private void SelectParty(object sender, SelectionChangedEventArgs e)
    {
        if (register.SelectedItem is PartyRow row) Fill(row.Contact);
    }

    private async Task SearchAsync()
    {
        if (busy) return;
        appliedQuery = search.Text.Trim();
        appliedInactive = includeInactive.IsChecked == true;
        await LoadAsync(0);
    }

    private async void SearchClick(object sender, RoutedEventArgs e) => await SearchAsync();
    private async void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SearchAsync();
        }
    }

    private async void PreviousClick(object sender, RoutedEventArgs e) => await LoadAsync(Math.Max(0, offset - 50));
    private async void NextClick(object sender, RoutedEventArgs e) => await LoadAsync(offset + 50);
    private void NewClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        NewDraft();
        contactName.Focus();
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (busy || !save.IsEnabled) return;
        if (string.IsNullOrWhiteSpace(contactName.Text))
        {
            message.Text = "Enter the contact name.";
            contactName.Focus();
            return;
        }
        if (selected is not null && active.IsChecked == false && selected.Active &&
            !ActionFeedback.Confirm(this, "Deactivate this contact? Its identity and history will remain.",
                "Confirm contact status")) return;
        var role = customer.IsChecked == true
            ? supplier.IsChecked == true ? PartyTradingRole.Both : PartyTradingRole.Customer
            : supplier.IsChecked == true ? PartyTradingRole.Supplier : PartyTradingRole.None;
        var draft = new PartyDraft(contactName.Text, role, phone.Text, email.Text, address.Text, active.IsChecked == true);
        SetBusy(true);
        bool succeeded = false;
        try
        {
            var result = await workspace.SavePartyAsync(scope, selected, draft);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            succeeded = result.Succeeded;
            message.Text = result.Message ?? (succeeded ? "Contact saved." : "Contact not saved.");
        }
        finally { SetBusy(false); }
        if (AccessDenied) { Close(); return; }
        if (succeeded)
        {
            // Reload before allowing another save, so the revision is never reused.
            search.Text = "";
            appliedQuery = "";
            includeInactive.IsChecked = appliedInactive = true;
            NewDraft();
            await LoadAsync(0);
            if (!AccessDenied) message.Text = "Contact saved successfully.";
        }
    }

    private void KeyboardShortcut(object sender, KeyEventArgs e)
    {
        if (busy || e.IsRepeat) return;
        if (PageElements.HandleSearchShortcut(e, search)) return;
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.N && newParty.IsEnabled)
        {
            e.Handled = true;
            NewClick(sender, e);
        }
        else if (e.Key == Key.S && save.IsEnabled)
        {
            e.Handled = true;
            SaveClick(sender, e);
        }
    }

    private void CloseClick(object sender, RoutedEventArgs e) { if (!busy) Close(); }

    private sealed record PartyRow(PartyContact Contact)
    {
        public string Roles => (Contact.IsOwner ? "Owner" : Contact.LinkedOwner ? "Former owner" : "") +
            (Contact.TradingRole == PartyTradingRole.None ? "" :
                (Contact.LinkedOwner ? " + " : "") +
                (Contact.TradingRole == PartyTradingRole.Both ? "Customer + Supplier" : Contact.TradingRole.ToString()));
        public string Status => Contact.Active ? "Active" : "Inactive";
    }
}
