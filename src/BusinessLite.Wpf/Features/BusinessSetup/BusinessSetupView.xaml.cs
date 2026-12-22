using System.Windows;
using System.Windows.Controls;
using BusinessLite.Core.Setup;
using BusinessLite.Core.Presentation;

namespace BusinessLite.Wpf;

// The XAML view retains its fields while switching between setup and modules.
internal sealed partial class BusinessSetupView : UserControl
{
    private readonly BusinessSetupViewModel viewModel = new();

    internal Button Save { get; } = new() { Content = "Create business" };
    internal Button ListShops { get; } = new() { Content = "Businesses & modules" };
    internal Button SaveModules { get; } = new() { Content = "Save modules" };
    internal Button CompleteSetup { get; } = new() { Content = "Complete setup" };
    internal Button NewShop { get; } = new() { Content = "New business" };

    public BusinessSetupView()
    {
        InitializeComponent();
        DataContext = viewModel;
        foreach (var module in new[]
        {
            ShopModules.Billing, ShopModules.Purchase, ShopModules.Inventory, ShopModules.Customer,
            ShopModules.CustomerCredit, ShopModules.Supplier, ShopModules.SupplierPayables, ShopModules.SalesReturn,
            ShopModules.PurchaseReturn, ShopModules.CashRegister, ShopModules.Discount, ShopModules.SalesReports
        })
        {
            var label = ModuleLabel(module);
            var box = new CheckBox
            {
                Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
                Tag = module, Margin = new Thickness(0, 5, 5, 5), Foreground = ThemePalette.Get("Ink"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            box.Checked += (_, _) => ModuleChanged(box);
            box.Unchecked += (_, _) => ModuleChanged(box);
            NewModuleSwitches.Children.Add(box);
        }
    }

    private bool updatingModules;
    internal ShopModules SelectedModules => NewModuleSwitches.Children.OfType<CheckBox>()
        .Where(box => box.IsChecked == true).Aggregate(ShopModules.None, (flags, box) => flags | (ShopModules)box.Tag);

    private static string ModuleLabel(ShopModules module) => module switch
    {
        ShopModules.Billing => ShopUi.Text("Billing / POS", "बिलिंग"),
        ShopModules.Purchase => ShopUi.Text("Purchase", "खरीद"),
        ShopModules.Inventory => ShopUi.Text("Inventory", "स्टॉक"),
        ShopModules.Customer => ShopUi.Text("Customers", "ग्राहक"),
        ShopModules.CustomerCredit => ShopUi.Text("Customer credit", "उधार"),
        ShopModules.Supplier => ShopUi.Text("Suppliers", "सप्लायर"),
        ShopModules.SupplierPayables => ShopUi.Text("Supplier dues", "सप्लायर बकाया"),
        ShopModules.SalesReturn => ShopUi.Text("Sales return", "बिक्री वापसी"),
        ShopModules.PurchaseReturn => ShopUi.Text("Purchase return", "खरीद वापसी"),
        ShopModules.CashRegister => ShopUi.Text("Cash register", "गल्ला"),
        ShopModules.Discount => ShopUi.Text("Discount", "छूट"),
        ShopModules.SalesReports => ShopUi.Text("Reports", "रिपोर्ट"),
        _ => SetupNavigation.ModuleLabel(module)
    };

    private void ModuleChanged(CheckBox box)
    {
        if (updatingModules) return;
        ApplyModules(DeveloperSetup.ChangeModuleSelection(SelectedModules, (ShopModules)box.Tag, box.IsChecked == true));
    }

    private void ApplyModules(ShopModules modules)
    {
        updatingModules = true;
        try
        {
            foreach (var box in NewModuleSwitches.Children.OfType<CheckBox>())
                box.IsChecked = modules.HasFlag((ShopModules)box.Tag);
        }
        finally { updatingModules = false; }
    }

    internal void Render(StackPanel body, bool configureModules)
    {
        businessCard.Visibility = configureModules ? Visibility.Collapsed : Visibility.Visible;
        moduleCard.Visibility = configureModules ? Visibility.Visible : Visibility.Collapsed;
        newModuleCard.Visibility = businessCard.Visibility;
        ExistingOwner.Visibility = businessCard.Visibility;
        ownerNameFields.Visibility = businessCard.Visibility;
        ownerTitle.Text = configureModules ? ShopUi.Text("02   Confirm changes", "2. बदलाव की पुष्टि") : ShopUi.Text("03   Owner account", "3. मालिक का खाता");
        ownerDescription.Text = configureModules
            ? ShopUi.Text("Confirm the business owner before changing modules.", "कामों की सूची बदलने से पहले मालिक की पुष्टि करें।")
            : ShopUi.Text("Create an account or authorize an existing owner.", "नया मालिक जोड़ें या पुराना मालिक चुनें।");
        UpdateOwnerFields();

        ResizeFor(body);
        body.Children.Add(this);
    }

    internal void UpdateOwnerFields()
    {
        bool newOwner = businessCard.Visibility == Visibility.Visible && !UseExistingOwner;
        OwnerName.IsEnabled = newOwner;
        ownerConfirmationFields.Visibility = newOwner ? Visibility.Visible : Visibility.Collapsed;
        ownerPasswordLabel.Text = newOwner ? ShopUi.Text("Owner password (8+ characters)", "मालिक का पासवर्ड (कम से कम 8 अक्षर)") : ShopUi.Text("Owner password", "मालिक का पासवर्ड");
        System.Windows.Automation.AutomationProperties.SetName(OwnerPassword, ownerPasswordLabel.Text);
        ConfirmOwnerPassword.Clear();
    }

    internal void ClearCredentials()
    {
        OwnerPassword.Clear();
        ConfirmOwnerPassword.Clear();
    }

    internal void ResizeFor(StackPanel body)
    {
        double width = NativeLayout.FitWidth(body, 330);
        businessCard.Width = width;
        moduleCard.Width = width;
        newModuleCard.Width = width;
        ownerCard.Width = width;
    }

    internal string BusinessNameValue => viewModel.BusinessName;
    internal string BusinessTypeValue => BusinessType.Text;
    internal string OwnerUsernameValue => viewModel.OwnerUsername;
    internal string OwnerNameValue => viewModel.OwnerName;
    internal bool UseExistingOwner => viewModel.ExistingOwner;
    internal void ResetDraft()
    {
        viewModel.ResetDraft();
        BusinessType.SelectedIndex = -1;
        BusinessType.SetCurrentValue(ComboBox.TextProperty, string.Empty);
        ApplyModules(ShopModules.None);
    }

    internal bool Validate(Func<Control, string, bool> invalid)
    {
        var result = SetupValidation.ValidateBusiness(
            viewModel.BusinessName, BusinessType.Text, SelectedModules,
            viewModel.OwnerUsername, viewModel.OwnerName, viewModel.ExistingOwner,
            OwnerPassword.Password.Length);

        if (result.IsValid)
        {
            if (!UseExistingOwner && OwnerPassword.Password != ConfirmOwnerPassword.Password)
                return invalid(ConfirmOwnerPassword, ShopUi.Text("Owner passwords do not match.", "दोनों पासवर्ड एक जैसे नहीं हैं।"));
            return true;
        }

        Control field = result.Field switch
        {
            SetupField.BusinessName => BusinessName,
            SetupField.BusinessType => BusinessType,
            SetupField.BusinessProfile => NewModuleSwitches.Children.OfType<CheckBox>().First(),
            SetupField.OwnerUsername => OwnerUsername,
            SetupField.OwnerName => OwnerName,
            SetupField.OwnerPassword => OwnerPassword,
            _ => throw new InvalidOperationException("Unexpected business validation field.")
        };

        return invalid(field, result.Message);
    }
}
