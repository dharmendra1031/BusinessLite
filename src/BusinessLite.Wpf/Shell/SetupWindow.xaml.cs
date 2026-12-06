using static BusinessLite.Wpf.PageElements;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.Wpf;

internal sealed partial class SetupWindow : Window, ISetupPageHost
{
    private readonly AuthenticationFeature authentication;
    private readonly BusinessSetupView businessSetupView = new();
    private readonly BusinessSetupFeature businessFeature;
    private readonly LicenceFeature licenceFeature;
    private readonly DevelopmentWorkspace workspaceState;
    private readonly ActionFeedback feedback;
    private readonly ProductFeature productFeature;
    private readonly bool uiTest;
    private string path => workspaceState.DatabasePath;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private TextBox username => authentication.View.Username;
    private SetupPage currentPage;
    private PasswordBox? ActiveDeveloperInput() => currentPage switch
    {
        SetupPage.BusinessSetup => businessSetupView.SetupDeveloperPassword,
        SetupPage.BusinessModules => businessSetupView.ModuleDeveloperPassword,
        SetupPage.Licence => licenceFeature.View.DeveloperPassword,
        _ => null
    };
    private TextBox developerName => authentication.View.DeveloperName;
    private TextBox business => businessSetupView.BusinessName;
    private TextBox type => businessSetupView.BusinessType;
    private TextBox owner => businessSetupView.OwnerUsername;
    private TextBox ownerName => businessSetupView.OwnerName;
    private PasswordBox ownerPassword => businessSetupView.OwnerPassword;
    private ComboBox profile => businessSetupView.Profile;
    private TextBlock modules => businessSetupView.Modules;
    private Button commission => authentication.View.Commission;
    private Button login => authentication.View.Login;
    private Button save => businessSetupView.Save;
    private Button logout => authentication.Logout;
    private CheckBox existingOwner => businessSetupView.ExistingOwner;
    private Button listShops => businessSetupView.ListShops;
    private ComboBox shops => businessSetupView.Shops;
    private StackPanel switches => businessSetupView.Switches;
    private Button saveModules => businessSetupView.SaveModules;
    private Button newShop => businessSetupView.NewShop;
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
    private bool ownerMode => workspaceState.OwnerMode;
    private OwnerPreviewSession? ownerSession => workspaceState.OwnerSession;
    private Button ownerSwitch => authentication.OwnerSwitch;
    private OwnerBusinessPreview? preview => workspaceState.SelectedBusiness;
    private bool signedIn => workspaceState.DeveloperSignedIn;
    internal int ExitCode { get; private set; }

    internal SetupWindow(DevelopmentWorkspace workspaceState, OfflineLicense licence, bool test)
    {
        this.workspaceState = workspaceState;
        uiTest = test;
        InitializeComponent();

        feedback = new ActionFeedback(this, shell, feedbackRoot, busyCard,
            busyTitle, busyDetail, busyProgress, status, test);
        productFeature = new ProductFeature(this, workspaceState, feedback, status, test);
        authentication = new AuthenticationFeature(this, workspaceState, status,
            BusinessPage, ShowDashboard);
        licenceFeature = new LicenceFeature(this, workspaceState, licence, ActiveDeveloperInput, status);
        businessFeature = new BusinessSetupFeature(this, workspaceState, businessSetupView, ActiveDeveloperInput, status,
            authentication.LoginPage);
        body.SizeChanged += (_, _) => FitPage();
        ApplyStyle();
        var sessionTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        sessionTimer.Tick += (_, _) =>
        {
            if (!feedback.IsBusy && ownerSession?.IsExpired == true)
            {
                authentication.LoginPage();
                status.Text = "Owner access timed out. Sign in again.";
            }
        };
        Closing += (_, e) =>
        {
            if (feedback.IsBusy)
                e.Cancel = true;
        };
        Closed += (_, _) =>
        {
            sessionTimer.Stop();
            workspaceState.Dispose();
        };

        sessionTimer.Start();
        authentication.LoginPage();
        Loaded += (_, _) =>
        {
            FitWorkArea();
            FitPage();
            username.Focus();
        };
#if BUSINESSLITE_UI_SMOKE
        if (test)
            Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(TestFlow));
#endif
    }

    private static readonly Brush Ink = ThemePalette.Get("Ink");
    private static readonly Brush Muted = ThemePalette.Get("Muted");
    private static readonly Brush Teal = ThemePalette.Get("Primary");
    private static readonly Brush Line = ThemePalette.Get("Line");

    private FrameworkElement[] SharedPageControls() =>
    [
        save, logout, listShops, saveModules, newShop,
        licencePage, activateLicence,
        refreshLicence, status, ownerSelect, ownerBack, ownerSwitch
    ];

    private FrameworkElement[] Reusable() =>
    [
        .. SharedPageControls(),
        username, developerName, commission, login, ownerEntry, ownerLogin, ownerBusinesses,
        business, type, owner, ownerName, ownerPassword, profile, modules, existingOwner, shops, switches,
        computerId, licenceKey, licenceStatus, authentication.View.Password,
        businessSetupView.SetupDeveloperPassword, businessSetupView.ModuleDeveloperPassword,
        licenceFeature.View.DeveloperPassword,
        .. productFeature.ReusableControls
    ];

    private sealed class ProfileTextConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => value is ShopProfile selected ? SetupNavigation.ProfileLabel(selected) : "";
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    private void ApplyStyle()
    {
        var template = new DataTemplate(typeof(ShopProfile));
        var itemLabel = new FrameworkElementFactory(typeof(TextBlock));
        itemLabel.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = new ProfileTextConverter() });
        template.VisualTree = itemLabel;
        profile.ItemTemplate = template;
        foreach (var item in Reusable())
        {
            if (item is Control control) control.Foreground = Ink;
            if (item is TextBox text)
            {
                text.Padding = new Thickness(9, 6, 9, 6);
                text.BorderBrush = Line;
                text.BorderThickness = new Thickness(1);
            }
            if (item is PasswordBox pass)
            {
                pass.Padding = new Thickness(9, 6, 9, 6);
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
        modules.Foreground = Muted;
        modules.MaxWidth = 294;
        licenceStatus.Foreground = Ink;
        commission.Content = "Create test installation";
        login.Content = "Sign in";
        save.Content = "Create business";
        listShops.Content = "Businesses & modules";
        logout.Content = "Sign out";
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
        ClearFieldError();
        // Clear every screen-owned credential when leaving or reopening a page.
        authentication.View.Password.Clear();
        businessSetupView.ClearCredentials();
        licenceFeature.View.ClearCredentials();
        currentPage = page;
        ownerLogin.IsDefault = false;
        ownerSelect.IsDefault = false;
        productFeature.Reset();
        PageLifecycle.Clear([.. SharedPageControls(), .. productFeature.ControlsToDetach], body, navigation, footer, footerFrame);
        status.Text = "";
        body.HorizontalAlignment = signedIn || preview is not null ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        body.MaxWidth = signedIn || preview is not null ? double.PositiveInfinity : 460;
        shell.ColumnDefinitions[0].Width = new GridLength(signedIn || preview is not null ? 222 : 310);
        SidebarView.Render(navigation, page, signedIn, ownerMode, preview,
            newShop, listShops, licencePage, logout, productFeature.NavigationButton, ownerSwitch, ownerBack);
        body.Children.Add(Copy(SetupNavigation.Breadcrumb(page, signedIn, preview is not null), 12, Muted, true));
        var heading = Copy(title, preview is not null ? 26 : 32, Ink, true);
        heading.Margin = new Thickness(0, 7, 0, 6);
        body.Children.Add(heading);
        AnimateHeading(heading);
        var desc = Copy(SetupNavigation.Description(signedIn, ownerMode, preview), 14, Muted);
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
    private void FitPage() => NativeLayout.FitPage(body, contentHost, productFeature.List, productFeature.Editor, signedIn || preview is not null);

    private Control? invalidField;
    StackPanel ISetupPageHost.OpenPage(SetupPage page)
    {
        Page(page);
        if (page is SetupPage.BusinessSetup or SetupPage.BusinessModules)
        {
            login.IsDefault = false;
            commission.IsDefault = false;
            save.IsDefault = false;
            saveModules.IsDefault = false;
            activateLicence.IsDefault = false;
        }
        if (page is SetupPage.Commission or SetupPage.DeveloperLogin or SetupPage.OwnerLogin or SetupPage.Licence)
        {
            save.IsDefault = false;
            saveModules.IsDefault = false;
            if (page != SetupPage.Licence)
                activateLicence.IsDefault = false;
        }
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
            invalidField.BorderBrush = Line;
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

    private void BusinessPage() => businessFeature.Open();

    private void ShowDashboard(OwnerBusinessPreview selected)
    {
        Page(SetupPage.Dashboard);
        var dashboard = new DashboardView(selected);
        dashboard.ResizeFor(body);
        body.Children.Add(dashboard);
        FitPage();
        PrepareKeyboard(ownerBack);
    }
}
