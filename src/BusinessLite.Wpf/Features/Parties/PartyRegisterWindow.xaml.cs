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
            (scope.InstallationSetupComplete && scope.BusinessSetupComplete ? ShopUi.Text(" • Existing contacts", " • मौजूदा खाते") : ShopUi.Text(" • Setup staging", " • दुकान सेटअप"));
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
                message.Text = result.Message ?? ShopUi.Text("Contact register unavailable.", "खाते नहीं दिख सके।");
                return;
            }
            offset = target;
            hasNext = result.Value.Count > 50;
            register.ItemsSource = result.Value.Take(50).Select(p => new PartyRow(p)).ToArray();
            pageLabel.Text = ShopUi.Text("Page ", "पेज ") + (offset / 50 + 1);
            register.SelectedIndex = result.Value.Count > 0 ? 0 : -1;
            if (result.Value.Count == 0) NewDraft();
            message.Text = result.Value.Count == 0 ? ShopUi.Text("No contacts match this search.", "कोई ग्राहक या सप्लायर नहीं मिला।") :
                ShopUi.Text("Select a contact or create a new one. Ownership cannot be granted here.", "खाता चुनें या नया जोड़ें।");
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
        editorTitle.Text = contact is null ? ShopUi.Text("New contact", "नया खाता") : ShopUi.Text("Edit contact", "खाते की जानकारी बदलें");
        ownerLabel.Text = contact?.LinkedOwner == true
            ? contact.IsOwner ? ShopUi.Text("Owner • linked to local ownership", "दुकान का मालिक") : ShopUi.Text("Historical owner link", "पुराना मालिक")
            : ShopUi.Text("Customer / supplier contact", "ग्राहक / सप्लायर");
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
            message.Text = ShopUi.Text("Enter the contact name.", "नाम भरें।");
            contactName.Focus();
            return;
        }
        if (selected is not null && active.IsChecked == false && selected.Active &&
            !ActionFeedback.Confirm(this, ShopUi.Text("Deactivate this contact? Its identity and history will remain.", "यह खाता बंद करें? पुराना हिसाब सुरक्षित रहेगा।"),
                ShopUi.Text("Confirm contact status", "खाते की स्थिति की पुष्टि"))) return;
        var role = customer.IsChecked == true
            ? supplier.IsChecked == true ? PartyTradingRole.Both : PartyTradingRole.Customer
            : supplier.IsChecked == true ? PartyTradingRole.Supplier : PartyTradingRole.None;
        if (selected is null && role == PartyTradingRole.None)
        {
            message.Text = ShopUi.Text("Choose customer or supplier.", "ग्राहक या सप्लायर चुनें।");
            return;
        }
        var draft = new PartyDraft(contactName.Text, role, phone.Text, email.Text, address.Text, active.IsChecked == true);
        SetBusy(true);
        bool succeeded = false;
        try
        {
            var result = await workspace.SavePartyAsync(scope, selected, draft);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            succeeded = result.Succeeded;
            message.Text = result.Message ?? (succeeded ? ShopUi.Text("Contact saved.", "खाता सेव हो गया।") : ShopUi.Text("Contact not saved.", "खाता सेव नहीं हुआ।"));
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
            if (!AccessDenied) message.Text = ShopUi.Text("Contact saved successfully.", "खाता सेव हो गया।");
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
        public string Roles => (Contact.IsOwner ? ShopUi.Text("Owner", "मालिक") : Contact.LinkedOwner ? ShopUi.Text("Former owner", "पुराना मालिक") : "") +
            (Contact.TradingRole == PartyTradingRole.None ? "" :
                (Contact.LinkedOwner ? " + " : "") +
                (Contact.TradingRole == PartyTradingRole.Both ? ShopUi.Text("Customer + Supplier", "ग्राहक और सप्लायर") :
                    Contact.TradingRole == PartyTradingRole.Customer ? ShopUi.Text("Customer", "ग्राहक") : ShopUi.Text("Supplier", "सप्लायर")));
        public string Status => Contact.Active ? ShopUi.Text("Active", "चालू") : ShopUi.Text("Inactive", "बंद");
    }
}
