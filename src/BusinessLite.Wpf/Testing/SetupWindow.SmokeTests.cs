using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;
using BusinessLite.Core.Database;

namespace BusinessLite.Wpf;

internal sealed partial class SetupWindow
{
    // Test-only aliases keep the scenario readable without polluting the production shell.
    private BusinessSetupView businessSetupView => businessFeature.View;
    private string path => workspaceState.DatabasePath;
    private TextBox username => authentication.View.Username;
    private TextBox developerName => authentication.View.DeveloperName;
    private TextBox business => businessFeature.View.BusinessName;
    private ComboBox type => businessFeature.View.BusinessType;
    private TextBox owner => businessFeature.View.OwnerUsername;
    private TextBox ownerName => businessFeature.View.OwnerName;
    private PasswordBox ownerPassword => businessFeature.View.OwnerPassword;
    private PasswordBox confirmOwnerPassword => businessFeature.View.ConfirmOwnerPassword;
    private CheckBox NewModule(ShopModules module) =>
        businessSetupView.NewModuleSwitches.Children.OfType<CheckBox>().Single(box => (ShopModules)box.Tag == module);
    private Button commission => authentication.View.Commission;
    private Button login => authentication.View.Login;
    private Button save => businessFeature.View.Save;
    private Button logout => authentication.Logout;
    private CheckBox existingOwner => businessFeature.View.ExistingOwner;
    private Button listShops => businessFeature.View.ListShops;
    private ComboBox shops => businessFeature.View.Shops;
    private StackPanel switches => businessFeature.View.Switches;
    private Button saveModules => businessFeature.View.SaveModules;
    private Button newShop => businessFeature.View.NewShop;
    private Button licencePage => licenceFeature.View.LicencePage;
    private TextBox computerId => licenceFeature.View.ComputerId;
    private TextBox licenceKey => licenceFeature.View.LicenceKey;
    private TextBlock licenceStatus => licenceFeature.View.LicenceStatus;
    private Button activateLicence => licenceFeature.View.ActivateLicence;
    private Button refreshLicence => licenceFeature.View.RefreshLicence;
    private Button ownerEntry => authentication.View.OwnerEntry;
    private Button ownerLogin => authentication.View.OwnerLogin;
    private Button ownerSelect => authentication.OwnerSelect;
    private Button ownerBack => authentication.OwnerBack;
    private ComboBox ownerBusinesses => authentication.OwnerBusinesses;
    private Button ownerSwitch => authentication.OwnerSwitch;

    // Login password only; developer workspace pages must not request it again.
    private PasswordBox password => authentication.View.Password;

    private void AssertCredentialsCleared()
    {
        if (new[] { authentication.View.Password, authentication.View.ConfirmPassword, businessSetupView.OwnerPassword, confirmOwnerPassword }
            .Any(input => input.Password.Length != 0 || input.DataContext is not null))
            throw new InvalidOperationException("A screen retained credential state after navigation.");
    }

    private void VerifyXamlShell()
    {
        if (!ReferenceEquals(Content, feedbackRoot) ||
            !ReferenceEquals(shell.Parent, feedbackRoot) ||
            !ReferenceEquals(busyCard.Parent, feedbackRoot) ||
            !ReferenceEquals(FindName("shell"), shell) ||
            !ReferenceEquals(FindName("body"), body) ||
            !ReferenceEquals(FindName("footer"), footer) ||
            !ReferenceEquals(FindName("navigation"), navigation) ||
            busyCard.Visibility != Visibility.Collapsed)
        {
            throw new InvalidOperationException("The compiled XAML window layout or feedback overlay is missing.");
        }
    }

    private void Capture(string name)
    {
        CaptureAtCurrentSize(name);
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE"))) return;
        double originalWidth = Width, originalHeight = Height;
        try
        {
            Width = 800; Height = 600; UpdateLayout(); FitPage(); CaptureAtCurrentSize(name + "-compact");
            Width = 680; Height = 500; UpdateLayout(); FitPage(); CaptureAtCurrentSize(name + "-narrow");
        }
        finally { Width = originalWidth; Height = originalHeight; UpdateLayout(); FitPage(); }
    }

    private void CaptureAtCurrentSize(string name)
    {
        string? output = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output); UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(shell);
        File.AppendAllText(Path.Combine(output, "display-metrics.txt"), $"{name}; dpi={dpi.PixelsPerInchX:0}x{dpi.PixelsPerInchY:0}; windowDIP={ActualWidth:0}x{ActualHeight:0}; clientDIP={shell.ActualWidth:0}x{shell.ActualHeight:0}; workAreaDIP={SystemParameters.WorkArea.Width:0}x{SystemParameters.WorkArea.Height:0}\n");
        bool developerPage = signedIn || currentPage is SetupPage.Commission or SetupPage.DeveloperLogin;
        bool frameworkLabelVisible = navigation.Children.OfType<TextBlock>().Any(label =>
            label.Name == "FrameworkLabel" && label.IsVisible);
        if (developerPage != Title.Contains("WPF") || developerPage != frameworkLabelVisible)
            throw new Exception("Technical identity visibility incorrect: " + name);
        if (name.StartsWith("06-") || name.StartsWith("07-"))
        {
            FrameworkElement input = name.StartsWith("06-") ? username : ownerBusinesses;
            FrameworkElement action = name.StartsWith("06-") ? ownerLogin : ownerSelect;
            var client = new Rect(shell.RenderSize);
            foreach (var element in new[] { input, action })
            {
                var bounds = element.TransformToAncestor(shell).TransformBounds(new Rect(element.RenderSize));
                if (!client.Contains(bounds) || !element.IsVisible || bounds.Width < (ReferenceEquals(element, input) ? 260 : 100) || bounds.Height < 36)
                    throw new InvalidOperationException($"Compact owner access layout clipped {element.Name}: {bounds} ({name}).");
            }
        }
        if (signedIn || name.StartsWith("09-") || name.StartsWith("10-") || name.StartsWith("11-"))
        {
            Button[] required = currentPage == SetupPage.DeveloperDashboard ? [developerRefresh] : name.StartsWith("09-") ? [productFeature.List.productAdd, productFeature.List.productEdit] :
                name.StartsWith("10-") || name.StartsWith("11-") ? [productFeature.Editor.productSave, productFeature.Editor.productCancel] :
                new[] { save, saveModules, activateLicence, refreshLicence }.Where(b => b.IsVisible).ToArray();
            if (!footerFrame.IsVisible || required.Length == 0 || status.Parent != footer)
                throw new Exception("Persistent action area missing: " + name);
            var viewport = new Rect(0, 0, shell.ActualWidth, shell.ActualHeight);
            var footerBounds = footerFrame.TransformToAncestor(shell).TransformBounds(new Rect(0, 0, footerFrame.ActualWidth, footerFrame.ActualHeight));
            foreach (var button in required)
            {
                var bounds = button.TransformToAncestor(shell).TransformBounds(new Rect(0, 0, button.ActualWidth, button.ActualHeight));
                if (!viewport.Contains(bounds) || !footerBounds.Contains(bounds) || bounds.Width <= 0 || bounds.Height <= 0)
                    throw new Exception("Action outside visible footer: " + name + " " + button.Content);
            }
        }
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(shell.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(shell.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(shell);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name + ".png")); encoder.Save(file);
    }

    private async void TestFlow()
    {
        try
        {
            VerifyXamlShell();
            AssertNormalLogin(setupRequired: true);
            if (HandleDeveloperShortcut(Key.F12, ModifierKeys.Control, false) ||
                HandleDeveloperShortcut(Key.F12, ModifierKeys.Control | ModifierKeys.Shift, true))
                throw new InvalidOperationException("Incorrect or repeated shortcut opened developer access.");
            if (!HandleDeveloperShortcut(Key.F12, ModifierKeys.Control | ModifierKeys.Shift, false) || currentPage != SetupPage.Commission)
                throw new InvalidOperationException("First-time developer shortcut failed.");
            if (!HandleDeveloperShortcut(Key.Escape, ModifierKeys.None, false))
                throw new InvalidOperationException("Commissioning cancel shortcut failed.");
            AssertNormalLogin(setupRequired: true);
            if (!HandleDeveloperShortcut(Key.F12, ModifierKeys.Control | ModifierKeys.Shift, false))
                throw new InvalidOperationException("Developer setup could not reopen.");
            string secret = Guid.NewGuid().ToString("N")[..8];
            if (!System.Windows.Data.BindingOperations.IsDataBound(productFeature.List.productAdd, Button.CommandProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.List.productEdit, Button.CommandProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.List.productFind, Button.CommandProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productSave, Button.CommandProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productCancel, Button.CommandProperty) ||
                productFeature.List.productAdd.Command is null || productFeature.List.productEdit.Command is null || productFeature.List.productFind.Command is not AsyncCommand ||
                productFeature.Editor.productSave.Command is not AsyncCommand || productFeature.Editor.productCancel.Command is null)
                throw new InvalidOperationException("Product navigation commands are not bound.");

            if (!System.Windows.Data.BindingOperations.IsDataBound(username, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(developerName, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(business, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(owner, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(type, System.Windows.Controls.Primitives.Selector.SelectedItemProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(existingOwner, System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty))
                throw new Exception("Setup XAML bindings missing");
            if (password.DataContext is LoginViewModel || ownerPassword.DataContext is BusinessSetupViewModel)
                throw new Exception("Password field attached to non-secret draft state");
            if (authentication.View.Parent != body ||
                !ReferenceEquals(authentication.View.FindName("Username"), username) ||
                !ReferenceEquals(authentication.View.FindName("Password"), password) ||
                !ReferenceEquals(authentication.View.FindName("DeveloperName"), developerName) ||
                commission.Visibility != Visibility.Visible || login.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Commissioning is not hosted as an intact XAML login view.");

            var confirmation = authentication.View.ConfirmPassword;
            if (!confirmation.IsVisible || confirmation.DataContext is not null)
                throw new InvalidOperationException("Initial setup password confirmation missing.");
            Click(commission);
            if (invalidField != developerName || File.Exists(path))
                throw new InvalidOperationException("Empty developer name allowed installation.");
            username.SetCurrentValue(TextBox.TextProperty, "developer"); developerName.SetCurrentValue(TextBox.TextProperty, "Test Developer");
            ClearFieldError();
            status.Text = "";
            AssertTab(developerName, username, true);
            AssertTab(username, password, true);
            AssertTab(password, confirmation, true);
            password.Password = "seven77";
            Click(commission);
            if (invalidField != password || File.Exists(path))
                throw new InvalidOperationException("Weak password allowed installation.");
            password.Password = secret;
            Click(commission);
            if (invalidField != confirmation || File.Exists(path))
                throw new InvalidOperationException("Missing confirmation allowed installation.");
            confirmation.Password = "different-password";
            Click(commission);
            if (invalidField != confirmation || !status.Text.Contains("do not match") || File.Exists(path))
                throw new InvalidOperationException("Mismatched passwords allowed installation.");
            ClearFieldError();
            status.Text = "";
            password.Clear(); confirmation.Clear();
            Capture("01-initial-setup");
            password.Password = secret; confirmation.Password = secret;
            Click(commission);
            if (!File.Exists(path) || confirmation.IsVisible || confirmation.Password.Length != 0 ||
                password.Password.Length != 0 || !string.IsNullOrEmpty(status.Text))
                throw new InvalidOperationException("Installation must open clean developer sign-in without retaining credentials or a setup notice.");
            if (authentication.View.Parent != body || password.Parent is null ||
                commission.Visibility != Visibility.Collapsed || developerName.IsVisible ||
                login.Visibility != Visibility.Visible || password.DataContext is not null)
                throw new InvalidOperationException("Developer login did not restore its native password field.");
            if (body.Children.Count != 1 || !ReferenceEquals(body.Children[0], authentication.View))
                throw new InvalidOperationException("Developer Login must show only the sign-in card without a duplicate page heading.");
            Capture("02-login");
            AssertTab(username, password, true); AssertTab(password, username, false);
            if (!login.IsDefault || commission.IsDefault || ownerEntry.IsDefault ||
                !ownerEntry.IsVisible || authentication.View.ConfirmPassword.IsVisible ||
                Equals(login.Background, ownerEntry.Background))
                throw new Exception("Login action hierarchy or mode visibility incorrect");
            AssertTab(password, login, true);
            AssertTab(login, ownerEntry, true);
            username.SetCurrentValue(TextBox.TextProperty, ""); password.Password = "wrong"; Click(login);
            if (signedIn || invalidField != username || !status.Text.Contains("username")) throw new Exception("Required login field not highlighted");
            username.SetCurrentValue(TextBox.TextProperty, "developer");
            password.Clear();
            Click(login);
            if (signedIn || invalidField != password || !status.Text.Contains("password"))
                throw new Exception("Empty password not highlighted");
            password.Password = "wrong";
            Click(login);
            if (signedIn || invalidField != password || password.Password.Length != 0 ||
                username.Text != "developer" || !status.Text.Contains("Sign in unsuccessful"))
                throw new Exception("Wrong login accepted or retry state lost");
            password.Password = secret; Click(login);
            if (!signedIn) throw new Exception("Correct login denied");
            if (HandleDeveloperShortcut(Key.F12, ModifierKeys.Control | ModifierKeys.Shift, false))
                throw new InvalidOperationException("Developer shortcut changed an authenticated workspace.");
            AssertCredentialsCleared();
            if (currentPage != SetupPage.DeveloperDashboard || !navigation.Children.Contains(developerDashboardNav) ||
                DashboardValue("DeveloperBusinessCount") != "0" || DashboardValue("DeveloperPendingCount") != "0" ||
                DashboardValue("DeveloperDatabase") != "Connected" || DashboardValue("DeveloperLicence") != "Not activated")
                throw new InvalidOperationException("Developer overview did not show actual fresh installation values.");
            Capture("16-developer-dashboard");
            Click(developerRefresh);
            if (invalidField is not null || DashboardValue("DeveloperDatabase") != "Connected")
                throw new InvalidOperationException("Overview refresh requires an active session, not another password.");
            Click(newShop);
            AssertCredentialsCleared();
            if (password.IsVisible || businessSetupView.FindName("SetupDeveloperPassword") is not null ||
                !ReferenceEquals(authentication.View.Password.Parent, authentication.View.passwordHost))
                throw new InvalidOperationException("Business setup exposed a developer password control.");
            if (businessSetupView.Parent != body ||
                !ReferenceEquals(businessSetupView.FindName("BusinessName"), business) ||
                !ReferenceEquals(businessSetupView.FindName("OwnerPassword"), ownerPassword) ||
                businessSetupView.businessCard.Visibility != Visibility.Visible ||
                businessSetupView.moduleCard.Visibility != Visibility.Collapsed ||
                businessSetupView.newModuleCard.Visibility != Visibility.Visible ||
                ownerPassword.DataContext is not null || password.DataContext is not null)
                throw new InvalidOperationException("Business setup XAML layout or credential isolation is missing.");
            AssertTab(business, type, true);
            AssertTab(type, business, false);
            AssertTab(type, NewModule(ShopModules.Billing), true);
            AssertTab(NewModule(ShopModules.Billing), type, false);
            if (type.Items.Count < 8 || type.IsEditable || businessSetupView.FindName("Profile") is not null ||
                businessSetupView.SelectedModules != ShopModules.None)
                throw new InvalidOperationException("Shop types and independent module selection missing.");
            NewModule(ShopModules.SupplierPayables).IsChecked = true;
            if (businessSetupView.SelectedModules != (ShopModules.SupplierPayables | ShopModules.Supplier | ShopModules.Purchase))
                throw new InvalidOperationException("Required supplier modules not selected.");
            NewModule(ShopModules.Purchase).IsChecked = false;
            if (businessSetupView.SelectedModules != ShopModules.Supplier)
                throw new InvalidOperationException("Dependent module was not cleared.");
            NewModule(ShopModules.Supplier).IsChecked = false;
            NewModule(ShopModules.SalesReports).IsChecked = true;
            if (businessSetupView.SelectedModules != (ShopModules.Billing | ShopModules.SalesReports))
                throw new InvalidOperationException("Billing dependency was not selected.");

            if (!save.IsDefault || login.IsDefault) throw new Exception("Business default action missing");
            Click(save);
            if (invalidField != business || !status.Text.Contains("business name")) throw new Exception("Required business field not highlighted");
            business.SetCurrentValue(TextBox.TextProperty, "Snack Shop"); Click(save);
            if (invalidField != type || business.Text != "Snack Shop") throw new Exception("Validation lost input");
            ClearFieldError(); status.Text = "";
            business.SetCurrentValue(TextBox.TextProperty, "Snack Shop"); Capture("03-business-setup");
            if (business.Text != "Snack Shop") throw new Exception("Resize lost business input");
            business.SetCurrentValue(TextBox.TextProperty, "Snack Shop"); type.SetCurrentValue(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, type.Items[0]); owner.SetCurrentValue(TextBox.TextProperty, "owner"); ownerName.SetCurrentValue(TextBox.TextProperty, "Owner");
            ownerPassword.Password = secret;
            confirmOwnerPassword.Password = "wrong-confirmation";
            Click(save);
            if (invalidField != confirmOwnerPassword || !status.Text.Contains("do not match") || business.Text != "Snack Shop")
                throw new InvalidOperationException("Owner password confirmation did not protect business creation.");
            confirmOwnerPassword.Password = secret;
            double normalWidth = Width, normalHeight = Height;
            Width = 800; Height = 600; UpdateLayout(); FitPage();
            Click(save);
            Width = normalWidth; Height = normalHeight; UpdateLayout(); FitPage();
            if (!status.Text.Contains("saved")) throw new Exception("Setup failed");
            if (business.Text.Length != 0 || type.SelectedIndex != -1 || owner.Text.Length != 0 ||
                ownerName.Text.Length != 0 || existingOwner.IsChecked == true || businessSetupView.SelectedModules != ShopModules.None)
                throw new InvalidOperationException("Successful creation retained the previous business draft.");
            AssertCredentialsCleared();
            business.SetCurrentValue(TextBox.TextProperty, "Retry shop");
            type.SetCurrentValue(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, type.Items[0]);
            owner.SetCurrentValue(TextBox.TextProperty, "owner");
            ownerName.SetCurrentValue(TextBox.TextProperty, "Duplicate owner");
            ownerPassword.Password = secret;
            confirmOwnerPassword.Password = secret;
            Click(save);
            if (!signedIn || invalidField != owner || !status.Text.Contains("Username already exists") || business.Text != "Retry shop")
                throw new InvalidOperationException("Duplicate owner username did not receive specific validation.");
            AssertCredentialsCleared();
            existingOwner.IsChecked = true;
            if (confirmOwnerPassword.IsVisible)
                throw new InvalidOperationException("Existing owner incorrectly requires password confirmation.");
            ownerPassword.Password = "wrong-owner";
            Click(save);
            if (!signedIn || currentPage != SetupPage.BusinessSetup ||
                !status.Text.Contains("Existing owner authorization failed") || business.Text != "Retry shop")
                throw new InvalidOperationException("Existing owner denial lost developer session or draft.");
            AssertCredentialsCleared();
            using var db = LocalDatabase.Open(path);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Businesses WHERE SetupComplete=0 AND BusinessType=$shopType AND BillingEnabled=1 AND SalesReportsEnabled=1 AND InventoryEnabled=0 AND PurchaseEnabled=0 AND SupplierEnabled=0 AND CustomerEnabled=0;";
            cmd.Parameters.AddWithValue("$shopType", (string)type.Items[0]);
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 1) throw new Exception("Staged business missing");
            cmd.Parameters.Clear();
            Click(developerDashboardNav);
            if (DashboardValue("DeveloperBusinessCount") != "1")
                throw new InvalidOperationException("Dashboard did not refresh the verified business count using the session.");
            Click(developerRefresh);
            if (DashboardValue("DeveloperBusinessCount") != "1" || DashboardValue("DeveloperPendingCount") != "1")
                throw new InvalidOperationException("Dashboard count did not reflect the saved business.");
            AssertCredentialsCleared();
            Click(listShops);
            if (shops.SelectedItem is not StagedShop) throw new Exception("Business navigation failed");
            if (businessSetupView.Parent != body ||
                !ReferenceEquals(businessSetupView.FindName("Shops"), shops) ||
                businessSetupView.moduleCard.Visibility != Visibility.Visible ||
                businessSetupView.businessCard.Visibility != Visibility.Collapsed ||
                ownerName.IsVisible || existingOwner.IsVisible || confirmOwnerPassword.IsVisible ||
                password.IsVisible || businessSetupView.FindName("ModuleDeveloperPassword") is not null ||
                password.Password.Length != 0 || ownerPassword.Password.Length != 0)
                throw new InvalidOperationException("Module configuration XAML layout or credential cleanup is missing.");
            if (!saveModules.IsDefault || save.IsDefault) throw new Exception("Module default action missing");
            AssertCredentialsCleared();
            var discount = switches.Children.OfType<CheckBox>().Single(box => box.Tag is ShopModules flag && flag == ShopModules.Discount);
            var billing = switches.Children.OfType<CheckBox>().Single(box => box.Tag is ShopModules flag && flag == ShopModules.Billing);
            billing.IsChecked = false;
            if (!status.Text.Contains("requires Billing"))
                throw new InvalidOperationException("Module dependency warning missing.");
            Click(saveModules);
            if (!status.Text.Contains("requires Billing") || shops.SelectedItem is not StagedShop unchanged ||
                !unchanged.Modules.HasFlag(ShopModules.Billing))
                throw new InvalidOperationException("Invalid module configuration was not rejected.");
            billing.IsChecked = true;
            discount.IsChecked = true; owner.SetCurrentValue(TextBox.TextProperty, "owner"); ownerPassword.Password = secret; Click(saveModules);
            if (!status.Text.Contains("Modules saved") || shops.SelectedItem is not StagedShop changed || !changed.Modules.HasFlag(ShopModules.Discount))
                throw new Exception("Module UI persistence failed");
            ownerPassword.Password = secret;
            Click(businessSetupView.CompleteSetup);
            if (!status.Text.Contains("valid software licence") || ownerPassword.Password.Length != 0 ||
                shops.SelectedItem is not StagedShop pendingSetup || pendingSetup.SetupComplete)
                throw new InvalidOperationException("Unlicensed business setup completion was not blocked.");
            Capture("04-modules");
            Click(licencePage);
            if (licenceFeature.View.Parent != body ||
                !ReferenceEquals(licenceFeature.View.FindName("ComputerId"), computerId) ||
                !ReferenceEquals(licenceFeature.View.FindName("LicenceKey"), licenceKey) ||
                !licenceFeature.View.SelectLicenceFile.IsVisible ||
                password.IsVisible || licenceFeature.View.FindName("DeveloperPassword") is not null ||
                !computerId.IsReadOnly || password.DataContext is not null ||
                password.Password.Length != 0)
                throw new InvalidOperationException("Licence XAML layout or credential isolation is missing.");
            AssertCredentialsCleared();
            Capture("05-licence");
            if (!licenceStatus.Text.Contains("StateMissing")) throw new Exception("Missing licence state not shown");
            if (!activateLicence.IsDefault || saveModules.IsDefault) throw new Exception("Licence default action missing");
            Click(refreshLicence);
            if (!licenceStatus.Text.Contains("StateMissing") || password.Password.Length != 0)
                throw new Exception("Licence status refresh failed without a password");
            licenceKey.Text = "invalid"; Click(activateLicence);
            if (!licenceStatus.Text.Contains("StateMissing") || !status.Text.Contains("billing remains disabled") ||
                licenceKey.Text.Length != 0 || password.Password.Length != 0 ||
                File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "licence.state")))
                throw new Exception("Unprovisioned activation accepted");
            Click(logout);
            if (signedIn || password.Password.Length != 0) throw new Exception("Logout failed");
            AssertCredentialsCleared();
            AssertNormalLogin(setupRequired: false);
            if (!HandleDeveloperShortcut(Key.F12, ModifierKeys.Control | ModifierKeys.Shift, false) || currentPage != SetupPage.DeveloperLogin || signedIn)
                throw new InvalidOperationException("Existing installation developer shortcut failed.");
            username.SetCurrentValue(TextBox.TextProperty, "developer");
            password.Password = secret;
            Click(ownerEntry);
            AssertNormalLogin(setupRequired: false);
            AssertCredentialsCleared();
            DeveloperSetup.StageBusiness(path, "developer", secret, "Other shop", "Retail", ShopProfile.FullRetail, "other", "Other", secret);
            DeveloperSetup.StageBusiness(path, "developer", secret, "Tea Shop", "Counter", ShopProfile.BillingOnly, "owner", "", secret, true);
            if (authentication.View.Parent != body ||
                ownerLogin.Visibility != Visibility.Visible ||
                login.Visibility != Visibility.Collapsed || developerName.IsVisible ||
                password.DataContext is not null)
                throw new InvalidOperationException("Owner login exposed developer fields or secret draft state.");
            authentication.View.SelectLanguage(true);
            if (!ShopUi.Hindi || !Equals(ownerLogin.Content, "दुकान खोलें") || password.Password.Length != 0)
                throw new InvalidOperationException("Hindi login language switch failed.");
            ShopUi.Initialize(Path.GetDirectoryName(workspaceState.DatabasePath)!);
            if (!ShopUi.Hindi) throw new InvalidOperationException("Hindi preference was not persisted.");
            authentication.View.SelectLanguage(false);
            if (ShopUi.Hindi || !Equals(ownerLogin.Content, "Sign in"))
                throw new InvalidOperationException("English login language switch failed.");
            Capture("06-owner-login");
            username.SetCurrentValue(TextBox.TextProperty, "developer"); password.Password = secret; Click(ownerLogin);
            if (!ownerMode || ownerSession is not null || !status.Text.Contains("denied")) throw new Exception("Developer entered owner mode");
            username.SetCurrentValue(TextBox.TextProperty, "owner"); password.Password = secret; Click(ownerLogin);
            if (!ownerMode || signedIn || ownerBusinesses.Items.Count != 2 || password.Password.Length != 0) throw new Exception("Owner selection isolation failed");
            if (authentication.SelectionView.Parent != body ||
                !ReferenceEquals(authentication.SelectionView.FindName("BusinessSelector"), ownerBusinesses))
                throw new InvalidOperationException("Business selection is not hosted as an intact XAML view.");
            Capture("07-owner-selection");
            Click(ownerSelect);
            if (preview is null || preview.BusinessName != "Snack Shop" || signedIn || password.Password.Length != 0 ||
                navigation.Children.Contains(newShop)) throw new Exception("Owner preview failed");
            var dashboard = body.Children.OfType<DashboardView>().Single();
            if (dashboard.DataContext is not DashboardViewModel dashboardModel ||
                dashboardModel.BusinessName != "Snack Shop" ||
                dashboard.businessName.Text != "Snack Shop" ||
                !System.Windows.Data.BindingOperations.IsDataBound(dashboard.configuredModules, ItemsControl.ItemsSourceProperty) ||
                !dashboardModel.EnabledModules.Contains(SetupNavigation.ModuleLabel(ShopModules.Discount)))
                throw new InvalidOperationException("Dashboard XAML bindings or authorized snapshot are missing.");
            if (!navigation.Children.Contains(dashboardNav) ||
                !dashboard.quickActions.Children.OfType<Button>().Any(b => Equals(b.Content, "Billing preview")) ||
                !dashboard.quickActions.Children.OfType<Button>().Any(b => Equals(b.Content, "Products")) ||
                !dashboardModel.SetupStatus.Contains("Setup incomplete"))
                throw new InvalidOperationException("Dashboard navigation, quick actions or setup state missing.");
            if (HandleDeveloperShortcut(Key.F12, ModifierKeys.Control | ModifierKeys.Shift, false))
                throw new InvalidOperationException("Owner session allowed developer shortcut.");
            Capture("08-owner-dashboard");
            Click(productFeature.NavigationButton); await CommandCompletion(productFeature.NavigationButton);
            if (!System.Windows.Data.BindingOperations.IsDataBound(productFeature.List.productGrid, ItemsControl.ItemsSourceProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.List.productSearch, TextBox.TextProperty) ||
                productFeature.List.productGrid.Columns.Count != 5)
                throw new Exception("Product XAML bindings or columns missing");
            if (productFeature.List.Parent != body ||
                !ReferenceEquals(productFeature.List.FindName("productGrid"), productFeature.List.productGrid) ||
                !ReferenceEquals(productFeature.List.FindName("productSearch"), productFeature.List.productSearch))
                throw new InvalidOperationException("Product list is not hosted as an intact XAML UserControl.");
            if (productFeature.List.productGrid.Items.Count != 0) throw new Exception("Unexpected initial products");
            Click(productFeature.List.productAdd);
            if (!System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productName, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productPrice, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productSku, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productBarcode, TextBox.TextProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productUnit, System.Windows.Controls.Primitives.Selector.SelectedItemProperty) ||
                !System.Windows.Data.BindingOperations.IsDataBound(productFeature.Editor.productTrack, System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty))
                throw new Exception("Product editor XAML bindings missing");
            if (productFeature.Editor.productUnit.SelectedItem is null)
                throw new Exception("Product editor default unit missing");
            if (productFeature.Editor.productName.Parent is null || productFeature.Editor.productPrice.Parent is null || productFeature.Editor.productName.Parent == productFeature.Editor.productPrice.Parent ||
                !navigation.Children.OfType<Border>().Any(border => border.Child is TextBlock label && label.Text.Contains("Snack Shop")))
                throw new Exception("Business SaaS-inspired product layout missing.");
            if (productFeature.Editor.Parent != body ||
                !ReferenceEquals(productFeature.Editor.FindName("productName"), productFeature.Editor.productName) ||
                !ReferenceEquals(productFeature.Editor.FindName("productPrice"), productFeature.Editor.productPrice))
                throw new InvalidOperationException("Product editor is not hosted as an intact XAML UserControl.");
            if (productFeature.Editor.optionalCard.Visibility != Visibility.Visible ||
                productFeature.Editor.classification.IsExpanded || productFeature.Editor.identification.IsExpanded)
                throw new InvalidOperationException("Optional product details must start collapsed below the required fields.");
            if (productFeature.Editor.productTrack.Visibility != Visibility.Collapsed ||
                productFeature.Editor.productTrack.IsVisible ||
                productFeature.Editor.productTrack.IsChecked == true)
                throw new Exception("Inventory OFF shows or enables tracking");
            Click(productFeature.Editor.productSave); await CommandCompletion(productFeature.Editor.productSave);
            if (invalidField != productFeature.Editor.productName) throw new Exception("Product name validation missing");
            productFeature.Editor.productName.SetCurrentValue(TextBox.TextProperty, "Samosa"); productFeature.Editor.productPrice.SetCurrentValue(TextBox.TextProperty, "10"); productFeature.Editor.productSku.SetCurrentValue(TextBox.TextProperty, "SN-1"); productFeature.Editor.productBarcode.SetCurrentValue(TextBox.TextProperty, "4006381333932");
            Click(productFeature.Editor.productSave); await CommandCompletion(productFeature.Editor.productSave);
            if (invalidField != productFeature.Editor.productBarcode) throw new Exception("Invalid barcode not highlighted");
            productFeature.Editor.productBarcode.SetCurrentValue(TextBox.TextProperty, "4006381333931");
            Capture("10-product-create");
            string outcomeBeforeProductSave = feedback.LastOutcome;
            Click(productFeature.Editor.productSave); await CommandCompletion(productFeature.Editor.productSave);
            if (productFeature.List.Parent != body ||
                productFeature.List.productGrid.Parent is null ||
                productFeature.List.productSearch.Parent is null)
                throw new InvalidOperationException("Returning to the catalogue detached its XAML controls.");
            if (productFeature.List.productGrid.Items.Count != 1) throw new Exception("Product create UI failed");
            if (productFeature.List.productGrid.Columns[2] is not DataGridTextColumn priceColumn ||
                priceColumn.ElementStyle is null ||
                !priceColumn.ElementStyle.Setters.OfType<Setter>().Any(x =>
                    x.Property == TextBlock.TextAlignmentProperty && Equals(x.Value, TextAlignment.Right)))
                throw new InvalidOperationException("Product price column must use right-aligned numeric text.");
            Capture("09-products");
            if (feedback.LastOutcome != outcomeBeforeProductSave || status.Text != "Product saved." ||
                feedback.IsBusy || !shell.IsEnabled || !productFeature.List.productAdd.IsEnabled)
                throw new Exception("Inline success feedback, absence of outcome popup or action restoration missing");
            CaptureAtCurrentSize("12-inline-success");
            Click(productFeature.List.productAdd);
            if (productFeature.Editor.productName.Text.Length != 0 || productFeature.Editor.productPrice.Text.Length != 0 ||
                productFeature.Editor.productSku.Text.Length != 0 || productFeature.Editor.productBarcode.Text.Length != 0)
                throw new Exception("Product editor draft was not reset");
            productFeature.Editor.productName.SetCurrentValue(TextBox.TextProperty, "Duplicate"); productFeature.Editor.productPrice.SetCurrentValue(TextBox.TextProperty, "11"); productFeature.Editor.productSku.SetCurrentValue(TextBox.TextProperty, "SN-1");
            Click(productFeature.Editor.productSave); await CommandCompletion(productFeature.Editor.productSave);
            if (feedback.LastOutcome != "failure" || productFeature.Editor.productName.Text != "Duplicate" || feedback.IsBusy || !productFeature.Editor.productSave.IsEnabled)
                throw new Exception("Failure popup or input retention missing");
            Click(productFeature.Editor.productCancel); await CommandCompletion(productFeature.Editor.productCancel);
            if (productFeature.List.productGrid.Items.Count != 1) throw new Exception("Duplicate product was committed");
            productFeature.List.productSearch.SetCurrentValue(TextBox.TextProperty, "missing"); Click(productFeature.List.productFind); await CommandCompletion(productFeature.List.productFind);
            if (productFeature.List.productGrid.Items.Count != 0) throw new Exception("Product search failed");
            productFeature.List.productSearch.SetCurrentValue(TextBox.TextProperty, "SN-1"); Click(productFeature.List.productFind); await CommandCompletion(productFeature.List.productFind);
            if (productFeature.List.productGrid.Items.Count != 1) throw new Exception("Product SKU search failed");
            productFeature.List.productSearch.SetCurrentValue(TextBox.TextProperty, "04006381333931"); Click(productFeature.List.productFind); await CommandCompletion(productFeature.List.productFind);
            if (productFeature.List.productGrid.Items.Count != 1) throw new Exception("Equivalent barcode UI search failed");
            productFeature.List.productGrid.SelectedIndex = 0; Click(productFeature.List.productEdit);
            if (productFeature.Editor.Parent != body ||
                productFeature.Editor.identityCard.Visibility != Visibility.Collapsed ||
                productFeature.Editor.productName.IsVisible ||
                productFeature.Editor.productTrack.Visibility != Visibility.Collapsed ||
                !productFeature.Editor.productPrice.IsVisible)
                throw new Exception("Price-only editor exposed identity or inventory controls");
            productFeature.Editor.productPrice.SetCurrentValue(TextBox.TextProperty, "12.50"); Capture("11-product-price");
            Click(productFeature.Editor.productSave); await CommandCompletion(productFeature.Editor.productSave);
            if (productFeature.List.productGrid.Items.Count != 1 || productFeature.List.productGrid.Items[0] is not ProductDisplay changedProduct || changedProduct.Source.SellingPricePaise != 1250)
                throw new Exception("Product price UI failed");
            if (preview is not { } posScope || ownerSession is not { } posSession)
                throw new InvalidOperationException("POS smoke requires the selected owner business.");
            foreach (var (item, unit, price) in new (string, string, long)[]
            {
                ("अरहर दाल", "KG", 14000), ("चना दाल", "KG", 8500), ("बासमती चावल", "KG", 9000),
                ("चीनी", "KG", 4500), ("गेहूं आटा", "KG", 3500), ("सरसों तेल", "LTR", 15000),
                ("नमक 1 KG", "PCS", 2500), ("बिस्कुट 10", "PCS", 1000), ("साबुन", "PCS", 3500),
                ("हल्दी", "KG", 24000), ("जीरा", "KG", 48000), ("चायपत्ती", "KG", 40000)
            })
            {
                string[] category = item switch
                {
                    "अरहर दाल" => ["राशन", "दालें", "अरहर"],
                    "चना दाल" => ["राशन", "दालें", "चना"],
                    "बासमती चावल" => ["राशन", "चावल"],
                    "चीनी" => ["राशन", "चीनी"],
                    "बिस्कुट 10" => ["पैक सामान", "बिस्कुट"],
                    _ => ["अन्य"]
                };
                long id = posSession.CreateStagedProduct(posScope.BusinessId, posScope.LocationId, posScope.SettingsRevision,
                    new(item, unit, price, CategoryPath: category, Brand: item == "अरहर दाल" ? "Local" : null));
                if (item == "अरहर दाल")
                {
                    // Synthetic in-memory fixture, not a real product photo.
                    var pixels = new byte[] { 30, 190, 240, 255 };
                    var frame = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96,
                        PixelFormats.Bgra32, null, pixels, 4);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
                    using var photo = new MemoryStream();
                    encoder.Save(photo);
                    byte[] bytes = photo.ToArray();
                    var group = posSession.ReadCategoryMaster(posScope.BusinessId, posScope.LocationId).Single(c => c.Name == "राशन");
                    posSession.SaveMasterImage(posScope.BusinessId, posScope.LocationId, posScope.SettingsRevision,
                        MasterImageKind.Category, group.Id, bytes);
                    posSession.SaveMasterImage(posScope.BusinessId, posScope.LocationId, posScope.SettingsRevision,
                        MasterImageKind.Product, id, bytes);
                }
            }
            await PosPreviewWindow.CaptureSmokeAsync(this, workspaceState, posScope);
            await PurchaseWindow.VerifyLayoutAsync(this, workspaceState, posScope);
            await InventoryPartyLayoutSmoke.VerifyAsync(this, workspaceState, posScope);
            await InvoiceCashLayoutSmoke.VerifyAsync(this, workspaceState, posScope);
            Click(ownerSwitch);
            if (ownerBusinesses.Items.Count != 2 || password.Password.Length != 0) throw new Exception("Business switch list failed");
            ownerBusinesses.SelectedIndex = 1;
            Click(ownerSelect);
            if (preview?.BusinessName != "Tea Shop" || password.Password.Length != 0) throw new Exception("Passwordless authorized switch failed");
            var nextDashboard = body.Children.OfType<DashboardView>().Single();
            if (ReferenceEquals(dashboard, nextDashboard) || dashboard.Parent is not null ||
                nextDashboard.DataContext is not DashboardViewModel nextModel ||
                nextModel.BusinessName != "Tea Shop" || nextDashboard.businessName.Text != "Tea Shop")
                throw new InvalidOperationException("Dashboard retained the former business view after switching.");
            Click(productFeature.NavigationButton); await CommandCompletion(productFeature.NavigationButton);
            if (productFeature.List.productGrid.Items.Count != 0) throw new Exception("Other business catalogue leaked");
            var former = ownerSession;
            Click(ownerBack);
            if (preview is not null || ownerSession is not null || ownerBusinesses.Items.Count != 0) throw new Exception("Owner logout failed");
            AssertNormalLogin(setupRequired: false);
            if (former is null || !former.IsExpired) throw new Exception("Owner session not invalidated");
            ExitCode = 0;
        }
        catch (Exception ex)
        {
            string? output = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
            if (!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                // Synthetic fixture only: retain the inner exception chain for CI investigation.
                File.AppendAllText(Path.Combine(output, "diagnostics.txt"), ex + Environment.NewLine);
            }
            ExitCode = 1;
        }
        Close();
    }

    private string DashboardValue(string name) => body.Children.OfType<WrapPanel>()
        .SelectMany(panel => panel.Children.OfType<Border>())
        .SelectMany(card => ((StackPanel)card.Child).Children.OfType<TextBlock>())
        .Single(value => value.Name == name).Text;

    private void AssertNormalLogin(bool setupRequired)
    {
        if (currentPage != SetupPage.OwnerLogin || signedIn || ownerSession is not null ||
            ownerMode == setupRequired || login.IsVisible || commission.IsVisible || ownerEntry.IsVisible ||
            developerName.IsVisible || authentication.View.ConfirmPassword.IsVisible ||
            !ownerLogin.IsVisible || ownerLogin.IsEnabled == setupRequired || Title != "BusinessLite" ||
            navigation.Children.OfType<TextBlock>().Any(label => label.Name == "FrameworkLabel"))
            throw new InvalidOperationException("Normal login exposes developer access or has incorrect setup state.");
    }

    private static Task CommandCompletion(Button button) =>
        (button.Command as AsyncCommand ?? throw new InvalidOperationException("Missing async command.")).ExecutionTask;

    private static void Click(Button button)
    {
        // RaiseEvent alone does not execute WPF's ICommandSource command.
        if (button.Command is { } command)
        {
            if (!command.CanExecute(button.CommandParameter))
                throw new InvalidOperationException("Bound button command is disabled.");
            command.Execute(button.CommandParameter);
            return;
        }

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void AssertTab(Control from, Control to, bool forward)
    {
        from.Focus();
        // Verify actual keyboard focus, including any control template children.
        bool focused = from.IsKeyboardFocusWithin;
        var request = new System.Windows.Input.TraversalRequest(forward ?
            System.Windows.Input.FocusNavigationDirection.Next : System.Windows.Input.FocusNavigationDirection.Previous);
        bool moved = from.MoveFocus(request);
        if (!focused || !moved || !to.IsKeyboardFocusWithin)
        {
            var actual = System.Windows.Input.Keyboard.FocusedElement as FrameworkElement;
            throw new Exception("Native tab traversal failed: " +
                System.Windows.Automation.AutomationProperties.GetName(from) + " -> " +
                System.Windows.Automation.AutomationProperties.GetName(to) +
                $"; initialFocus={focused}, moved={moved}, actual={actual?.Name ?? "(none)"}, " +
                $"fromVisible={from.IsVisible}, toVisible={to.IsVisible}, " +
                $"fromTab={from.TabIndex}, toTab={to.TabIndex}");
        }
    }

}
