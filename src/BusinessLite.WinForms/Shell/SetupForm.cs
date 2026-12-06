using static BusinessLite.WinForms.PageElements;
using BusinessLite.Core.Diagnostics;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;

namespace BusinessLite.WinForms;

internal sealed partial class SetupForm : Form, ISetupPageHost
{
    private readonly AuthenticationFeature authentication;
    private readonly BusinessSetupView businessSetupView = new();
    private readonly BusinessSetupFeature businessFeature;
    private readonly LicenceFeature licenceFeature;
    private readonly DevelopmentWorkspace workspaceState;
    private readonly ActionFeedback feedback;
    private readonly ProductFeature productFeature;
    private string path => workspaceState.DatabasePath;
    private readonly bool test;
    // A short heading colour transition changes only paint, not layout or input.
    private readonly System.Windows.Forms.Timer headingTimer = new() { Interval = 16 };
    private Label? animatedHeading;
    private long headingStart;
    private readonly Panel body = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = ThemePalette.Canvas };
    private readonly TableLayoutPanel contentHost = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
    private readonly FlowLayoutPanel footer = new()
    {
        Dock = DockStyle.Fill,
        AutoSize = false,
        Height = 90,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        Padding = new Padding(18, 6, 18, 8),
        Margin = Padding.Empty,
        BackColor = Color.White
    };
    private readonly FlowLayoutPanel navigation = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16, 24, 16, 16), BackColor = ThemePalette.Navy };
    private readonly TableLayoutPanel shell = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
    private readonly Label workspace = new() { Text = "Developer workspace", AutoSize = true, ForeColor = Color.FromArgb(148, 163, 184), Margin = new Padding(4, 4, 0, 20) };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(640, 0) };
    private TextBox username => authentication.View.Username;
    private TextBox password => authentication.View.Password;
    private TextBox developerName => authentication.View.DeveloperName;
    private TextBox business => businessSetupView.BusinessName;
    private TextBox type => businessSetupView.BusinessType;
    private TextBox owner => businessSetupView.OwnerUsername;
    private TextBox ownerName => businessSetupView.OwnerName;
    private TextBox ownerPassword => businessSetupView.OwnerPassword;
    private ComboBox profile => businessSetupView.Profile;
    private Label modules => businessSetupView.Modules;
    private Button commission => authentication.View.Commission;
    private Button login => authentication.View.Login;
    private Button save => businessSetupView.Save;
    private Button logout => authentication.Logout;
    private CheckBox existingOwner => businessSetupView.ExistingOwner;
    private Button listShops => businessSetupView.ListShops;
    private ComboBox shops => businessSetupView.Shops;
    private CheckedListBox switches => businessSetupView.Switches;
    private Button saveModules => businessSetupView.SaveModules;
    private Button newShop => businessSetupView.NewShop;
    private Button licencePage => licenceFeature.View.LicencePage;
    private TextBox computerId => licenceFeature.View.ComputerId;
    private TextBox licenceKey => licenceFeature.View.LicenceKey;
    private Label licenceStatus => licenceFeature.View.LicenceStatus;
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
    private bool fitting;
    private bool signedIn => workspaceState.DeveloperSignedIn;
    partial void ReportTestError(Exception ex);
    internal int ExitCode { get; private set; }

    internal SetupForm(DevelopmentWorkspace workspaceState, OfflineLicense licence, bool test)
    {
        this.workspaceState = workspaceState;
        this.test = test;
        Text = "BusinessLite | WinForms | Developer setup (development only)";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1120, 720); MinimumSize = new Size(640, 460);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10); BackColor = ThemePalette.Canvas;
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 222));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        contentHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        contentHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        contentHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        body.Margin = Padding.Empty;
        contentHost.Controls.Add(body, 0, 0); contentHost.Controls.Add(footer, 0, 1);
        footer.Visible = false;
        shell.Controls.Add(navigation, 0, 0); shell.Controls.Add(contentHost, 1, 0); feedback = new ActionFeedback(this, shell, status, contentHost, footer, test);
        productFeature = new ProductFeature(this, workspaceState, feedback, status, test);
        authentication = new AuthenticationFeature(this, workspaceState, status,
            () => { ownerPassword.Clear(); licenceKey.Clear(); },
            BusinessPage, ShowDashboard, exception => ReportTestError(exception));
        licenceFeature = new LicenceFeature(this, workspaceState, licence, password, ownerPassword, status);
        businessFeature = new BusinessSetupFeature(this, workspaceState, businessSetupView, password, status,
            () => licenceKey.Clear(), authentication.LoginPage, exception => ReportTestError(exception));
        ApplyStyle();
        body.SizeChanged += (_, _) => FitPage();
        status.TextChanged += (_, _) => { if (footer.Visible && status.Parent == footer) FitPage(); };
        headingTimer.Tick += (_, _) =>
        {
            if (animatedHeading is null || animatedHeading.IsDisposed) { headingTimer.Stop(); return; }
            double progress = Math.Min(1, System.Diagnostics.Stopwatch.GetElapsedTime(headingStart).TotalMilliseconds / 180);
            animatedHeading.ForeColor = Color.FromArgb((int)(Muted.R + (Ink.R - Muted.R) * progress),
                (int)(Muted.G + (Ink.G - Muted.G) * progress), (int)(Muted.B + (Ink.B - Muted.B) * progress));
            if (progress >= 1) { headingTimer.Stop(); animatedHeading = null; }
        };
        var sessionTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        sessionTimer.Tick += (_, _) => { if (!feedback.IsBusy && ownerSession?.IsExpired == true) { authentication.LoginPage(); status.Text = "Owner access timed out. Sign in again."; } };
        FormClosing += (_, e) => { if (feedback.IsBusy) e.Cancel = true; };
        FormClosed += (_, _) => { sessionTimer.Stop(); sessionTimer.Dispose(); headingTimer.Stop(); headingTimer.Dispose(); workspaceState.Dispose(); };
        sessionTimer.Start();
        authentication.LoginPage();
        Shown += (_, _) => { FitWorkArea(); FitPage(); username.Focus(); };
        DpiChanged += (_, _) => BeginInvoke(new Action(() => { FitWorkArea(); FitPage(); }));
#if BUSINESSLITE_UI_SMOKE
        if (test) Shown += (_,_) => TestFlow();
#endif
    }

    private static readonly Color Ink = ThemePalette.Ink;
    private static readonly Color Muted = ThemePalette.Muted;
    private static readonly Color Teal = ThemePalette.Primary;
    private static readonly Color Canvas = ThemePalette.Canvas;

    private Control[] Reusable() => [username,password,developerName,business,type,owner,ownerName,ownerPassword,
        profile,modules,commission,login,save,logout,existingOwner,listShops,shops,switches,saveModules,
        newShop,licencePage,computerId,licenceKey,licenceStatus,activateLicence,refreshLicence,status,workspace,ownerEntry,ownerLogin,ownerSelect,ownerBack,ownerBusinesses,ownerSwitch,.. productFeature.ReusableControls];

    private void ApplyStyle()
    {
        foreach (var control in Reusable())
        {
            control.Font = Font; control.ForeColor = Ink;
            if (control is TextBox text)
            {
                text.BorderStyle = BorderStyle.FixedSingle; text.BackColor = Color.White;
                text.Margin = new Padding(0, 0, 0, 8);
                if (!text.Multiline) { text.AutoSize = false; text.Height = 32; }
            }
            if (control is ComboBox combo) combo.FlatStyle = FlatStyle.Flat;
            if (control is Button button)
            {
                button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
                button.BackColor = Teal; button.ForeColor = Color.White; button.AutoSize = false;
                button.Size = new Size(190, 38); button.Margin = new Padding(0, 6, 8, 6);
                button.Cursor = Cursors.Hand;
                button.FlatAppearance.MouseOverBackColor = ThemePalette.Selected;
                button.FlatAppearance.MouseDownBackColor = Color.FromArgb(19, 59, 126);
            }
        }
        status.ForeColor = Ink; status.MaximumSize = new Size(660, 0);
        status.Margin = new Padding(0, 12, 0, 4);
        modules.ForeColor = Muted; modules.MaximumSize = new Size(300, 0);
        licenceStatus.ForeColor = Ink; licenceStatus.MaximumSize = new Size(570, 0);
        switches.BorderStyle = BorderStyle.None;
        switches.FormattingEnabled = true;
        switches.Format += (_, e) => { if (e.ListItem is ShopModules value) e.Value = SetupNavigation.ModuleLabel(value); };
        switches.Height = 252;
        switches.BackColor = Color.White;
        commission.Text = "Create test installation"; login.Text = "Sign in";
        save.Text = "Create business"; listShops.Text = "Businesses && modules";
        licencePage.Text = "Software licence"; logout.Text = "Sign out";
        newShop.Text = "New business"; refreshLicence.Text = "Refresh status";
    }

    private void AnimateHeading(Label heading)
    {
        headingTimer.Stop(); animatedHeading = null;
        if (test || !Visible || !SystemInformation.IsMenuAnimationEnabled) return;
        animatedHeading = heading; heading.ForeColor = Muted;
        headingStart = System.Diagnostics.Stopwatch.GetTimestamp(); headingTimer.Start();
    }

    private FlowLayoutPanel Page(SetupPage page)
    {
        string title = SetupNavigation.Title(page);
        ClearFieldError(); headingTimer.Stop(); productFeature.Reset();
        PageLifecycle.Clear(Reusable(), body, footer, contentHost, navigation);
        shell.ColumnStyles[0].Width = Px(signedIn || preview is not null ? 222 : 310);
        SidebarView.Render(navigation, workspace, DeviceDpi, page, signedIn, ownerMode, preview,
            newShop, listShops, licencePage, logout, productFeature.NavigationButton, ownerSwitch, ownerBack);
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(20),
            BackColor = Canvas
        };
        body.Controls.Add(panel);
        panel.Controls.Add(new Label
        {
            Text = SetupNavigation.Breadcrumb(page, signedIn, preview is not null),
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 8)
        });
        var heading = new Label
        {
            Text = title,
            UseMnemonic = false,
            AutoSize = true,
            ForeColor = Ink,
            Font = new Font("Segoe UI", preview is not null ? 20 : 24, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 6)
        };
        panel.Controls.Add(heading); AnimateHeading(heading);
        panel.Controls.Add(new Label
        {
            Text = SetupNavigation.Description(signedIn, ownerMode, preview),
            AutoSize = true,
            ForeColor = Muted,
            MaximumSize = new Size(620, 0),
            Margin = new Padding(0, 0, 0, 12)
        });
        status.Text = "";
        return panel;
    }

    private void Actions(params Button[] buttons)
    {
        var row = new FlowLayoutPanel { AutoSize = false, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = Padding.Empty };
        foreach (var button in buttons)
        {
            button.Margin = new Padding(0, 2, 8, 2);
            Primary(row, button);
        }
        footer.Controls.Add(row);
        status.Margin = new Padding(0, 4, 0, 0);
        footer.Controls.Add(status);
        footer.Visible = true;
        FitPage();
    }

    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96.0);
    private void FitWorkArea() => NativeLayout.FitWorkArea(this);
    private void FitPage() => NativeLayout.FitPage(body, contentHost, footer, status, productFeature.List.productGrid,
        signedIn || preview is not null, DeviceDpi, ref fitting);

    private Control? invalidField;
    FlowLayoutPanel ISetupPageHost.OpenPage(SetupPage page) => Page(page);
    int ISetupPageHost.ContentWidth => body.ClientSize.Width;
    int ISetupPageHost.Dpi => DeviceDpi;

    void ISetupPageHost.ShowActions(Button first, Button second, Button defaultButton, Control focus)
    {
        Actions(first, second);
        AcceptButton = defaultButton;
        PrepareKeyboard(focus);
    }

    void ISetupPageHost.ShowSingleAction(Button button, Control focus)
    {
        Actions(button);
        AcceptButton = button;
        PrepareKeyboard(focus);
    }

    void ISetupPageHost.CompleteInlinePage(Button? defaultButton, Control focus)
    {
        AcceptButton = defaultButton;
        FitPage();
        PrepareKeyboard(focus);
    }

    void ISetupPageHost.FocusField(Control control) => PrepareKeyboard(control);
    void ISetupPageHost.RefreshLayout() => FitPage();
    void ISetupPageHost.ClearValidation() => ClearFieldError();
    void ISetupPageHost.ShowValidation(Control control, string message) => Invalid(control, message);
    void ISetupPageHost.ReturnToOwnerLogin() => authentication.OwnerLoginPage();

    private void ClearFieldError()
    {
        if (invalidField is not null)
        {
            invalidField.BackColor = Color.White;
            invalidField = null;
        }
        status.ForeColor = Ink;
    }

    private bool Invalid(Control field, string message)
    {
        ClearFieldError();
        invalidField = field;
        field.BackColor = ThemePalette.ErrorBackground;
        status.ForeColor = ThemePalette.ErrorText;
        status.Text = message;
        if (body.Controls.Count == 1 && body.Controls[0] is ScrollableControl scroll)
            scroll.ScrollControlIntoView(field);
        field.Focus();
        return false;
    }

    // Native traversal follows the visual order of each container, including nested cards.
    private static void OrderTabs(Control container)
    {
        for (int i = 0; i < container.Controls.Count; i++)
        {
            Control child = container.Controls[i]; child.TabIndex = i;
            if (child is Panel)
            {
                child.TabStop = false;
                OrderTabs(child);
            }
            else if (child is Label) child.TabStop = false;
        }
    }

    private void PrepareKeyboard(Control first)
    {
        OrderTabs(shell);
        if (Visible) first.Focus();
    }

    private void BusinessPage() => businessFeature.Open();

    private void ShowDashboard(OwnerBusinessPreview selected)
    {
        var panel = Page(SetupPage.Dashboard);
        DashboardView.Render(panel, selected, Card, SetupNavigation.ModuleLabel, Ink, Muted);
        AcceptButton = null;
        FitPage();
        PrepareKeyboard(ownerBack);
    }
}
