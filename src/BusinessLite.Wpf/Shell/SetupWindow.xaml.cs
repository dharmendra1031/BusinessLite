using static BusinessLite.Wpf.PageElements;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

internal sealed partial class SetupWindow : Window, ISetupPageHost
{
    private readonly AuthenticationFeature authentication;
    private readonly BusinessSetupFeature businessFeature;
    private readonly LicenceFeature licenceFeature;
    private readonly DevelopmentWorkspace workspaceState;
    private readonly ActionFeedback feedback;
    private readonly ProductFeature productFeature;
    private readonly bool uiTest;
    private readonly OfflineLicense licence;
    private readonly Button developerDashboardNav = new() { Content = "Dashboard" };
    private readonly Button developerRefresh = new() { Content = "Refresh overview" };
    private readonly Button databaseStudio = new() { Content = "SQLite Management Studio" };
    private readonly Button dashboardNav = new() { Content = "Dashboard" };
    private readonly Button posPreview = new() { Content = "Start billing" };
    private readonly Button ordersNav = new() { Content = "Order Management" };
    private readonly Button partiesNav = new() { Content = "Party master" };
    private readonly Button purchaseNav = new() { Content = "Purchases" };
    private readonly Button inventoryNav = new() { Content = "Inventory" };
    private readonly Button cashNav = new() { Content = "Cash Register" };
    private readonly Button reportsNav = new() { Content = "Reports" };
    private readonly Button backupNav = new() { Content = "Backup & Restore" };
    private bool backupWindowOpen;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private SetupPage currentPage;
    private bool ownerMode => workspaceState.OwnerMode;
    private OwnerPreviewSession? ownerSession => workspaceState.OwnerSession;
    private OwnerBusinessPreview? preview => workspaceState.SelectedBusiness;
    private bool signedIn => workspaceState.DeveloperSignedIn;
    internal int ExitCode { get; private set; }
    internal bool RestoreRequested { get; private set; }

    internal SetupWindow(DevelopmentWorkspace workspaceState, OfflineLicense licence, bool test)
    {
        this.workspaceState = workspaceState;
        this.licence = licence;
        uiTest = test;
        InitializeComponent();

        feedback = new ActionFeedback(this, shell, feedbackRoot, busyCard,
            busyTitle, busyDetail, busyProgress, status, test);
        productFeature = new ProductFeature(this, workspaceState, feedback, status, test);
        authentication = new AuthenticationFeature(this, workspaceState, status,
            ShowDeveloperDashboard, ShowDashboard);
        licenceFeature = new LicenceFeature(this, workspaceState, licence, status, authentication.LoginPage);
        businessFeature = new BusinessSetupFeature(this, workspaceState, status,
            authentication.LoginPage);
        developerDashboardNav.Click += (_, _) =>
        {
            if (signedIn && !feedback.IsBusy) ShowDeveloperDashboard();
        };
        developerRefresh.Click += (_, _) =>
        {
            if (!signedIn || currentPage != SetupPage.DeveloperDashboard || feedback.IsBusy) return;
            ShowDeveloperDashboard();
        };
        dashboardNav.Click += (_, _) =>
        {
            if (!feedback.IsBusy && workspaceState.HasProductScope && preview is { } selected)
                ShowDashboard(selected);
        };
        databaseStudio.Click += (_, _) =>
        {
            if (!signedIn || ownerMode || feedback.IsBusy) return;
            try { workspaceState.CheckDeveloperSession(); }
            catch (UnauthorizedAccessException ex) { authentication.LoginPage(); status.Text = ex.Message; return; }
            catch (Exception ex) { BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(BusinessLite.Core.Diagnostics.DiagnosticOperation.BusinessList, ex); status.Text = "Database studio unavailable."; return; }
            new DatabaseStudioWindow(workspaceState) { Owner = this }.ShowDialog();
            if (workspaceState.DeveloperSessionExpired) { authentication.LoginPage(); status.Text = "Developer session expired. Sign in again."; }
        };
        partiesNav.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || preview is not { } selected) return;
            var window = new PartyRegisterWindow(workspaceState, selected) { Owner = this };
            window.ShowDialog();
            if (window.AccessDenied) authentication.OwnerLoginPage();
        };
        inventoryNav.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || preview is not { } selected ||
                !selected.Modules.HasFlag(ShopModules.Inventory)) return;
            if (!selected.InstallationSetupComplete || !selected.BusinessSetupComplete)
            {
                ActionFeedback.Notify(this, "Complete business setup before using inventory.", "Inventory", false);
                return;
            }
            var window = new InventoryWindow(workspaceState, selected) { Owner = this };
            window.ShowDialog();
            if (window.AccessDenied) authentication.OwnerLoginPage();
        };
        purchaseNav.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || preview is not { } selected ||
                !selected.Modules.HasFlag(ShopModules.Purchase)) return;
            if (!selected.InstallationSetupComplete || !selected.BusinessSetupComplete)
            {
                ActionFeedback.Notify(this, "Complete installation and business setup before posting purchases.", "Purchases", false);
                return;
            }
            var window = new PurchaseWindow(workspaceState, selected) { Owner = this };
            window.ShowDialog();
            if (window.AccessDenied) authentication.OwnerLoginPage();
        };
        backupNav.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || backupWindowOpen ||
                preview is not { InstallationSetupComplete: true, BusinessSetupComplete: true } ||
                ownerSession is not { } session) return;
            backupWindowOpen = true;
            try
            {
                var window = new BackupWindow(session, workspaceState.DatabasePath) { Owner = this };
                window.ShowDialog();
                RestoreRequested = window.RestoreRequested;
            }
            finally { backupWindowOpen = false; }
            if (RestoreRequested)
            {
                Close();
                return;
            }
            if (session.IsExpired) authentication.OwnerLoginPage();
        };
        reportsNav.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || preview is not { } selected ||
                !selected.Modules.HasFlag(ShopModules.SalesReports)) return;
            var window = new SalesReportWindow(workspaceState, selected) { Owner = this };
            window.ShowDialog();
            if (window.AccessDenied) authentication.OwnerLoginPage();
        };
        cashNav.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || preview is not { } selected ||
                !selected.Modules.HasFlag(ShopModules.CashRegister)) return;
            if (!selected.InstallationSetupComplete || !selected.BusinessSetupComplete)
            {
                ActionFeedback.Notify(this, "Complete business setup before opening cash register.", "Cash Register", false);
                return;
            }
            var window = new CashRegisterWindow(workspaceState, selected) { Owner = this };
            window.ShowDialog();
            if (window.AccessDenied) authentication.OwnerLoginPage();
        };
        ordersNav.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || preview is not { } selected ||
                !selected.InstallationSetupComplete || !selected.BusinessSetupComplete ||
                !selected.Modules.HasFlag(ShopModules.Billing)) return;
            var window = new InvoiceHistoryWindow(workspaceState, selected, allowAutoPrint: false) { Owner = this };
            window.ShowDialog();
            if (window.AccessDenied) authentication.OwnerLoginPage();
        };
        posPreview.Click += (_, _) =>
        {
            if (!workspaceState.HasProductScope || feedback.IsBusy || preview is not { } selected ||
                !selected.Modules.HasFlag(ShopModules.Billing)) return;
            var window = new PosPreviewWindow(workspaceState, selected) { Owner = this };
            window.ShowDialog();
            if (window.AccessDenied) authentication.OwnerLoginPage();
        };
        body.SizeChanged += (_, _) => FitPage();
        shell.SizeChanged += (_, _) => FitPage();
        contentHost.SizeChanged += (_, _) => FitPage();
        ApplyStyle();
        var sessionTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        sessionTimer.Tick += (_, _) =>
        {
            if (backupWindowOpen) return;
            if (!feedback.IsBusy && signedIn && workspaceState.DeveloperSessionExpired)
            {
                authentication.LoginPage();
                status.Text = "Developer session expired. Sign in again.";
            }
            else if (!feedback.IsBusy && ownerSession?.IsExpired == true)
            {
                authentication.LoginPage();
                status.Text = "Owner access timed out. Sign in again.";
            }
        };
        Closing += (_, e) =>
        {
            if (feedback.IsBusy || backupWindowOpen)
                e.Cancel = true;
        };
        Closed += (_, _) =>
        {
            sessionTimer.Stop();
            workspaceState.Dispose();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (HandleDeveloperShortcut(e.Key, Keyboard.Modifiers, e.IsRepeat))
                e.Handled = true;
        };
        sessionTimer.Start();
        authentication.LoginPage();
        Loaded += (_, _) =>
        {
            FitWorkArea();
            FitPage();
            authentication.View.Username.Focus();
        };
#if BUSINESSLITE_UI_SMOKE
        if (test)
            Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(TestFlow));
#endif
    }

    // Local window shortcut only. Opening the form never grants developer authorization.
    private bool HandleDeveloperShortcut(Key key, ModifierKeys modifiers, bool repeat)
    {
        if (repeat || feedback.IsBusy || signedIn || ownerSession is not null)
            return false;
        if (currentPage == SetupPage.OwnerLogin && key == Key.F12 &&
            modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            authentication.DeveloperLoginPage();
            return true;
        }
        if (currentPage is SetupPage.Commission or SetupPage.DeveloperLogin && key == Key.Escape &&
            modifiers == ModifierKeys.None)
        {
            authentication.LoginPage();
            return true;
        }
        return false;
    }

    private static readonly Brush Ink = ThemePalette.Get("Ink");
    private static readonly Brush Muted = ThemePalette.Get("Muted");
    private static readonly Brush Teal = ThemePalette.Get("Primary");
    private static readonly Brush Line = ThemePalette.Get("Line");

    private FrameworkElement[] SharedPageControls() =>
    [
        status, developerDashboardNav, developerRefresh,
        .. authentication.ControlsToDetach,
        .. businessFeature.ControlsToDetach,
        .. licenceFeature.ControlsToDetach
    ];

    private void ApplyStyle()
    {
        FrameworkElement[] controls =
        [
            developerRefresh,
            .. authentication.StyledControls,
            .. businessFeature.StyledControls,
            .. licenceFeature.StyledControls,
            .. productFeature.ReusableControls
        ];

        foreach (var item in controls)
        {
            if (item is Control control)
                control.Foreground = Ink;

            if (item is TextBox text)
            {
                text.Padding = new Thickness(9, 6, 9, 6);
                if (text != authentication.View.Username && text != authentication.View.DeveloperName)
                    text.BorderBrush = Line;
                text.BorderThickness = new Thickness(1);
            }
            if (item is PasswordBox pass)
            {
                pass.Padding = new Thickness(9, 6, 9, 6);
                if (pass != authentication.View.Password && pass != authentication.View.ConfirmPassword)
                    pass.BorderBrush = Line;
                pass.BorderThickness = new Thickness(1);
            }
            if (item is Button button)
            {
                button.Background = Teal.Clone();
                button.Foreground = Brushes.White;
                button.BorderThickness = new Thickness(0);
                button.MinHeight = 40;
                button.Padding = new Thickness(14, 8, 14, 8);
                button.Margin = new Thickness(0, 6, 8, 6);
                button.Cursor = System.Windows.Input.Cursors.Hand;
                button.MouseEnter += (_, _) => AnimateButton(button, true);
                button.MouseLeave += (_, _) => AnimateButton(button, false);
            }
        }

        status.Foreground = Ink;
        status.MaxWidth = 650;
        status.Margin = new Thickness(0, 12, 0, 0);
    }

    private void AnimateHeading(TextBlock heading)
    {
        if (uiTest || !IsLoaded || !SystemParameters.MenuAnimation) return;
        heading.BeginAnimation(OpacityProperty, new DoubleAnimation(0.78, 1, TimeSpan.FromMilliseconds(180))
        { FillBehavior = FillBehavior.Stop, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private void AnimateButton(Button button, bool hover)
    {
        if (uiTest || !SystemParameters.MenuAnimation || button.Background is not SolidColorBrush brush || brush.IsFrozen) return;
        var original = (Color)brush.GetAnimationBaseValue(SolidColorBrush.ColorProperty);
        var target = hover ? Color.FromRgb((byte)(original.R + (255 - original.R) * 0.06),
            (byte)(original.G + (255 - original.G) * 0.06), (byte)(original.B + (255 - original.B) * 0.06)) : original;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(brush.Color, target, TimeSpan.FromMilliseconds(150))
        { FillBehavior = FillBehavior.HoldEnd });
    }

    private void Page(SetupPage page)
    {
        string title = SetupNavigation.Title(page);
        if (!signedIn)
            title = page switch
            {
                SetupPage.OwnerSelection => ShopUi.Text(title, "दुकान चुनें"),
                SetupPage.Dashboard => ShopUi.Text(title, "आपकी दुकान"),
                SetupPage.Products => ShopUi.Text(title, "सामान"),
                SetupPage.ProductCreate => ShopUi.Text(title, "नया सामान"),
                SetupPage.ProductPrice => ShopUi.Text(title, "बिक्री का भाव बदलें"),
                _ => title
            };
        bool developerPage = signedIn || page is SetupPage.Commission or SetupPage.DeveloperLogin;
        Title = developerPage ? "BusinessLite | WPF | Developer setup (development only)" : "BusinessLite";
        ClearFieldError();
        // Clear every screen-owned credential when leaving or reopening a page.
        developerRefresh.IsDefault = false;
        authentication.ResetPageState();
        businessFeature.ResetPageState();
        licenceFeature.ResetPageState();
        currentPage = page;
        productFeature.Reset();
        PageLifecycle.Clear([.. SharedPageControls(), .. productFeature.ControlsToDetach], body, navigation, footer, footerFrame);
        status.Text = "";
        body.HorizontalAlignment = signedIn || preview is not null ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        body.MaxWidth = signedIn || preview is not null ? double.PositiveInfinity : 460;
        FitSidebar();
        SidebarView.Render(navigation, page, signedIn, ownerMode, preview,
            businessFeature.View.NewShop, businessFeature.View.ListShops,
            licenceFeature.View.LicencePage, authentication.Logout,
            productFeature.NavigationButton, authentication.OwnerSwitch, authentication.OwnerBack, databaseStudio, dashboardNav, posPreview, partiesNav, purchaseNav, inventoryNav, developerDashboardNav, cashNav, reportsNav, ordersNav, backupNav);
        // Each sign-in card provides its own title and instructions.
        // The first-install commissioning page retains its separate heading.
        if (page is SetupPage.OwnerLogin or SetupPage.DeveloperLogin) return;
        body.Children.Add(Copy(SetupNavigation.Breadcrumb(page, signedIn, preview is not null), 12, Muted, true));
        var heading = Copy(title, preview is not null ? 26 : 32, Ink, true);
        heading.Margin = new Thickness(0, 7, 0, 6);
        body.Children.Add(heading);
        AnimateHeading(heading);
        string description = page == SetupPage.OwnerLogin ? "Sign in to your business." :
            ownerMode && preview is { } active ? active.BusinessName + "  /  " + active.LocationName :
            SetupNavigation.Description(signedIn, ownerMode, preview);
        var desc = Copy(description, 13, Muted);
        desc.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(desc);
    }

    private void Actions(params Button[] buttons)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(0, 2, 8, 2);
            Primary(row, button);
        }
        footer.Children.Add(row);
        status.Margin = new Thickness(0, 4, 0, 0);
        footer.Children.Add(status);
        footerFrame.Visibility = Visibility.Visible;
        FitPage();
    }

    private void FitWorkArea() => NativeLayout.FitWorkArea(this);
    private void FitSidebar()
    {
        bool workspaceOpen = signedIn || preview is not null;
        double width = workspaceOpen ? 222 : Math.Clamp(shell.ActualWidth * 0.28, 190, 290);
        if (shell.ColumnDefinitions[0].Width.Value != width)
            shell.ColumnDefinitions[0].Width = new GridLength(width);
    }

    private void FitPage()
    {
        FitSidebar();
        NativeLayout.FitPage(body, contentHost, productFeature.List, productFeature.Editor, signedIn || preview is not null);
    }

    private Control? invalidField;
    StackPanel ISetupPageHost.OpenPage(SetupPage page)
    {
        Page(page);
        return body;
    }

    void ISetupPageHost.ShowActions(Button first, Button second, Button defaultButton, Control focus)
    {
        Actions(first, second);
        defaultButton.IsDefault = true;
        PrepareKeyboard(focus);
    }

    void ISetupPageHost.ShowSingleAction(Button button, Control focus)
    {
        Actions(button);
        button.IsDefault = true;
        PrepareKeyboard(focus);
    }

    void ISetupPageHost.CompleteInlinePage(Button? defaultButton, Control focus)
    {
        if (defaultButton is not null) defaultButton.IsDefault = true;
        FitPage();
        PrepareKeyboard(focus);
    }

    void ISetupPageHost.FocusField(Control control) => PrepareKeyboard(control);
    void ISetupPageHost.RefreshLayout() => FitPage();
    void ISetupPageHost.RefreshTabOrder()
    {
        int index = 0;
        OrderTabs(body, ref index);
        OrderTabs(footer, ref index);
        OrderTabs(navigation, ref index);
    }
    void ISetupPageHost.ClearValidation() => ClearFieldError();
    void ISetupPageHost.ShowValidation(Control control, string message) => Invalid(control, message);
    void ISetupPageHost.ReturnToOwnerLogin() => authentication.OwnerLoginPage();

    private void ClearFieldError()
    {
        if (invalidField is not null)
        {
            invalidField.ClearValue(Control.BackgroundProperty);
            if (invalidField == authentication.View.Username || invalidField == authentication.View.DeveloperName ||
                invalidField == authentication.View.Password || invalidField == authentication.View.ConfirmPassword)
                invalidField.ClearValue(Control.BorderBrushProperty);
            else invalidField.BorderBrush = Line;
            invalidField = null;
        }
        status.Foreground = Ink;
    }

    private bool Invalid(Control field, string message)
    {
        ClearFieldError();
        invalidField = field;
        field.Background = ThemePalette.Get("ErrorBackground");
        field.BorderBrush = ThemePalette.Get("ErrorText");
        status.Foreground = ThemePalette.Get("ErrorText");
        status.Text = message;
        field.BringIntoView();
        field.Focus();
        return false;
    }

    private static void OrderTabs(DependencyObject element, ref int index)
    {
        // Hidden mode-specific fields must not participate in the active tab order.
        if (element is UIElement { Visibility: not Visibility.Visible })
            return;

        // Logical order follows the authored layout, not template visuals.
        // A UserControl is a container, not an individual input field.
        if (element is UserControl userControl)
        {
            if (userControl.Content is DependencyObject content)
                OrderTabs(content, ref index);
            return;
        }

        if (element is Control control)
        {
            if (control.IsTabStop && control.Focusable && control.IsEnabled)
                control.TabIndex = index++;
            return;
        }
        foreach (object child in LogicalTreeHelper.GetChildren(element))
            if (child is DependencyObject node) OrderTabs(node, ref index);
    }

    private void PrepareKeyboard(Control first)
    {
        // A newly attached UserControl needs its template and layout before
        // keyboard focus can move into the authored fields.
        if (IsLoaded)
        {
            UpdateLayout();
            FitPage();
            UpdateLayout();
        }

        int index = 0;
        OrderTabs(body, ref index);
        OrderTabs(footer, ref index);
        OrderTabs(navigation, ref index);

        if (IsLoaded)
        {
            first.BringIntoView();
            first.Focus();
        }
    }

    private void ShowDeveloperDashboard()
    {
        if (!signedIn || ownerMode) return;
        DeveloperOverview? overview = null;
        LicenceStatus? licenceStatus = null;
        string message = "";
        try
        {
            overview = workspaceState.ReadDeveloperOverview();
            licenceStatus = licence.Check();
        }
        catch (UnauthorizedAccessException ex) { authentication.LoginPage(); status.Text = ex.Message; return; }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(BusinessLite.Core.Diagnostics.DiagnosticOperation.BusinessList, ex);
            message = "Overview unavailable. Refresh to retry.";
        }

        Page(SetupPage.DeveloperDashboard);
        var cards = new WrapPanel();
        body.Children.Add(cards);
        string licenceText = licenceStatus?.Status switch
        {
            "Valid" => "Verified",
            "Expired" => "Expired",
            "StateMissing" or "NotActivated" => "Not activated",
            null => "Not checked",
            _ => "Verification failed"
        };
        void OverviewCard(string label, string value, string detail, string name)
        {
            var card = Card(cards, body, label, detail, 290);
            var text = Copy(value, 24, Ink, true);
            text.Name = name;
            card.Children.Add(text);
        }

        OverviewCard("Local database", overview is null ? "Not checked" : "Connected",
            "Local installation database", "DeveloperDatabase");
        OverviewCard("Active businesses", overview?.ActiveBusinesses.ToString() ?? "Not checked",
            "Registered active shops", "DeveloperBusinessCount");
        OverviewCard("Pending business setup", overview?.IncompleteBusinesses.ToString() ?? "Not checked",
            "Active shops with incomplete setup", "DeveloperPendingCount");
        OverviewCard("Software licence", licenceText, "Offline licence verification", "DeveloperLicence");
        var setup = Card(body, body, "Installation readiness",
            overview is null ? "Refresh to verify the installation." :
            overview.InstallationComplete ? "Installation is marked complete. Individual business readiness still applies." :
            "Installation setup is incomplete. Live operations remain protected.", 620);
        setup.Children.Add(Copy("Use New business to create a shop, or Businesses & modules to configure it.", 13, Muted));
        Actions(developerRefresh);
        developerRefresh.IsDefault = true;
        status.Text = message;
        PrepareKeyboard(developerRefresh);
    }

    private void ShowDashboard(OwnerBusinessPreview selected)
    {
        Page(SetupPage.Dashboard);
        var dashboard = new DashboardView(selected, posPreview, purchaseNav, inventoryNav, partiesNav,
            productFeature.NavigationButton, ordersNav, cashNav, reportsNav, workspaceState);
        dashboard.ResizeFor(body);
        body.Children.Add(dashboard);
        FitPage();
        PrepareKeyboard(authentication.OwnerBack);
    }
}
