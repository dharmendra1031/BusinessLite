using BusinessLite.Core.Setup;
using BusinessLite.Licensing;
using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.WinForms;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Development-only host. No production DB path or automatic recovery.
        bool test = args.SequenceEqual(new[] {"--ui-test"});
        if (!test && !args.SequenceEqual(new[] {"--development"})) return 2;
        string folder = test
            ? Path.Combine(Path.GetTempPath(), "BusinessLite-WinForms-" + Guid.NewGuid())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BusinessLite-Development", "WinForms");
        Directory.CreateDirectory(folder);
        try
        {
            using var window = new SetupForm(Path.Combine(folder, "Development.db"), test);
            Application.Run(window);
            return window.ExitCode;
        }
        finally { if (test) Directory.Delete(folder, true); }
    }
}

internal sealed partial class SetupForm : Form
{
    private readonly string path;
    private readonly bool test;
    private readonly Panel body = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(244,247,252) };
    private readonly TableLayoutPanel contentHost=new() { Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty };
    private readonly FlowLayoutPanel footer=new() { Dock=DockStyle.Fill,AutoSize=false,Height=90,
        FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(18,6,18,8),Margin=Padding.Empty,BackColor=Color.White };
    private readonly FlowLayoutPanel navigation = new() { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown, WrapContents=false, Padding=new Padding(16,24,16,16), BackColor=Color.FromArgb(19,39,68) };
    private readonly TableLayoutPanel shell = new() { Dock=DockStyle.Fill, ColumnCount=2, RowCount=1, Margin=Padding.Empty };
    private readonly Label workspace = new() { Text="Developer workspace", AutoSize=true, ForeColor=Color.FromArgb(148,163,184), Margin=new Padding(4,4,0,20) };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(640, 0) };
    private readonly TextBox username = new() { Width = 420, MaxLength = 128 };
    private readonly TextBox password = new() { Width = 420, UseSystemPasswordChar = true, MaxLength = 256 };
    private readonly TextBox developerName = new() { Width = 420, MaxLength = 200 };
    private readonly TextBox business = new() { Width = 420, MaxLength = 200 };
    private readonly TextBox type = new() { Width = 420, MaxLength = 100 };
    private readonly TextBox owner = new() { Width = 420, MaxLength = 128 };
    private readonly TextBox ownerName = new() { Width = 420, MaxLength = 200 };
    private readonly TextBox ownerPassword = new() { Width = 420, UseSystemPasswordChar = true, MaxLength = 256 };
    private readonly ComboBox profile = new() { Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label modules = new() { AutoSize = true, MaximumSize = new Size(620,0) };
    private readonly Button commission = new() { Text = "Initialize NEW test database", AutoSize = true };
    private readonly Button login = new() { Text = "Developer login", AutoSize = true };
    private readonly Button save = new() { Text = "Save staged business", AutoSize = true };
    private readonly Button logout = new() { Text = "Logout", AutoSize = true };
    private readonly CheckBox existingOwner = new() { Text="Use existing owner", AutoSize=true };
    private readonly Button listShops = new() { Text="Existing businesses / modules", AutoSize=true };
    private readonly ComboBox shops = new() { Width=420, DropDownStyle=ComboBoxStyle.DropDownList };
    private readonly CheckedListBox switches = new() { Width=420, Height=220, CheckOnClick=true };
    private readonly Button saveModules = new() { Text="Save modules", AutoSize=true };
    private readonly Button newShop = new() { Text="New business", AutoSize=true };
    private readonly OfflineLicense licence;
    private readonly Button licencePage = new() { Text="Software licence", AutoSize=true };
    private readonly TextBox computerId = new() { Width=550, ReadOnly=true };
    private readonly TextBox licenceKey = new() { Width=550, Height=110, Multiline=true, ScrollBars=ScrollBars.Vertical, MaxLength=65536 };
    private readonly Label licenceStatus = new() { AutoSize=true, MaximumSize=new Size(620,0) };
    private readonly Button activateLicence = new() { Text="Activate licence", AutoSize=true };
    private readonly Button refreshLicence = new() { Text="Refresh status", AutoSize=true };
    private readonly Button ownerEntry=new() { Text="Owner sign in" };
    private readonly Button ownerLogin=new() { Text="Sign in as owner" };
    private readonly Button ownerSelect=new() { Text="Open business preview" };
    private readonly Button ownerBack=new() { Text="Back to sign in" };
    private readonly ComboBox ownerBusinesses=new() { DropDownStyle=ComboBoxStyle.DropDownList };
    private bool ownerMode;
    private OwnerPreviewSession? ownerSession;
    private readonly Button ownerSwitch=new() { Text="Switch business" };
    private OwnerBusinessPreview? preview;
    private bool fitting;
    private bool signedIn;
    private string developer = "";
    internal int ExitCode { get; private set; }

    internal SetupForm(string path, bool test)
    {
        this.path = path;
        this.test = test;
        licence = new OfflineLicense(Path.Combine(Path.GetDirectoryName(path)!, "licence.state"));
        Text = "BusinessLite | WinForms | Developer setup (development only)";
        StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(1120,720); MinimumSize=new Size(640,460);
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Segoe UI",10); BackColor=Color.FromArgb(244,247,252);
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,222));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        contentHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        contentHost.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        contentHost.RowStyles.Add(new RowStyle(SizeType.Absolute,0));
        body.Margin=Padding.Empty;
        contentHost.Controls.Add(body,0,0);contentHost.Controls.Add(footer,0,1);
        footer.Visible=false;
        shell.Controls.Add(navigation,0,0);shell.Controls.Add(contentHost,1,0);InstallBusyCard();
        ApplyStyle();
        profile.FormattingEnabled=true;
        profile.Format+=(_,e)=> { if(e.ListItem is ShopProfile selected) e.Value=ProfileLabel(selected); };
        profile.Items.AddRange(Enum.GetValues<ShopProfile>().Cast<object>().ToArray());
        profile.SelectedIndex=0;
        profile.SelectedIndexChanged += (_,_) => { if(profile.SelectedItem is ShopProfile selected) modules.Text=DeveloperSetup.ProfileDescription(selected); };
        commission.Click += (_,_) => Commission();
        login.Click += (_,_) => Login();
        save.Click += (_,_) => Save();
        logout.Click += (_,_) => LoginPage();
        listShops.Click += (_,_) => ListShops();
        newShop.Click += (_,_) => BusinessPage();
        saveModules.Click += (_,_) => SaveModules();
        shops.SelectedIndexChanged += (_,_) => LoadModules();
        existingOwner.CheckedChanged += (_,_) => ownerName.Enabled=!existingOwner.Checked;
        licencePage.Click += (_,_) => LicencePage();
        activateLicence.Click += (_,_) => LicenceAction(true);
        refreshLicence.Click += (_,_) => LicenceAction(false);
        body.SizeChanged+=(_,_)=>FitPage();
        status.TextChanged+=(_,_)=> { if(footer.Visible && status.Parent==footer) FitPage(); };
        ownerEntry.Click+=(_,_)=>OwnerLoginPage();
        ownerBack.Click+=(_,_)=>LoginPage();
        ownerLogin.Click+=(_,_)=>OwnerSignIn();
        ownerSelect.Click+=(_,_)=>OpenOwnerBusiness();
        ownerSwitch.Click+=(_,_)=>ShowOwnerSelection();
        WireProducts();
        var sessionTimer=new System.Windows.Forms.Timer { Interval=5000 };
        sessionTimer.Tick+=(_,_)=> { if(!actionBusy && ownerSession?.IsExpired==true) { LoginPage();status.Text="Owner access timed out. Sign in again."; } };
        FormClosing+=(_,e)=> { if(actionBusy) e.Cancel=true; };
        FormClosed+=(_,_)=> { sessionTimer.Stop();sessionTimer.Dispose();headingTimer.Stop();headingTimer.Dispose();ownerSession?.Dispose(); };
        sessionTimer.Start();
        LoginPage();
        Shown+=(_,_)=> { FitWorkArea();FitPage();username.Focus(); };
        DpiChanged+=(_,_)=>BeginInvoke(new Action(()=> { FitWorkArea();FitPage(); }));
        if (test) Shown += (_,_) => TestFlow();
    }

    private static readonly Color Navy=Color.FromArgb(19,39,68);
    private static readonly Color Ink=Color.FromArgb(23,36,55);
    private static readonly Color Muted=Color.FromArgb(71,85,105);
    private static readonly Color Teal=Color.FromArgb(25,72,143);
    private static readonly Color Canvas=Color.FromArgb(244,247,252);

    private Control[] Reusable() => [username,password,developerName,business,type,owner,ownerName,ownerPassword,
        profile,modules,commission,login,save,logout,existingOwner,listShops,shops,switches,saveModules,
        newShop,licencePage,computerId,licenceKey,licenceStatus,activateLicence,refreshLicence,status,workspace,ownerEntry,ownerLogin,ownerSelect,ownerBack,ownerBusinesses,ownerSwitch,productsNav,productSearch,productFind,productGrid,productAdd,productEdit,productName,productUnit,productPrice,productSku,productBarcode,productTrack,productSave,productCancel];

    private static string ProfileLabel(ShopProfile value) => value switch
    {
        ShopProfile.BillingOnly => "Billing only",
        ShopProfile.BillingCredit => "Billing + Udhar",
        ShopProfile.BillingPurchase => "Billing + Purchase",
        ShopProfile.BillingInventory => "Billing + Inventory",
        ShopProfile.FullRetail => "Full retail",
        _ => value.ToString()
    };

    private static string ModuleLabel(ShopModules value) => value switch
    {
        ShopModules.SupplierPayables => "Supplier outstanding",
        ShopModules.CustomerCredit => "Customer credit / Udhar",
        ShopModules.SalesReturn => "Sales return",
        ShopModules.PurchaseReturn => "Purchase return",
        ShopModules.CashRegister => "Cash register",
        ShopModules.SalesReports => "Sales reports",
        _ => value.ToString()
    };

    private void ApplyStyle()
    {
        foreach(var control in Reusable())
        {
            control.Font=Font; control.ForeColor=Ink;
            if(control is TextBox text)
            {
                text.BorderStyle=BorderStyle.FixedSingle; text.BackColor=Color.White;
                text.Margin=new Padding(0,0,0,8);
                if(!text.Multiline) { text.AutoSize=false;text.Height=32; }
            }
            if(control is ComboBox combo) combo.FlatStyle=FlatStyle.Flat;
            if(control is Button button)
            {
                button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderSize=0;
                button.BackColor=Teal;button.ForeColor=Color.White;button.AutoSize=false;
                button.Size=new Size(190,38);button.Margin=new Padding(0,6,8,6);
                button.Cursor=Cursors.Hand;
                button.FlatAppearance.MouseOverBackColor=Color.FromArgb(32,81,154);
                button.FlatAppearance.MouseDownBackColor=Color.FromArgb(19,59,126);
            }
        }
        status.ForeColor=Ink; status.MaximumSize=new Size(660,0);
        status.Margin=new Padding(0,12,0,4);
        modules.ForeColor=Muted;modules.MaximumSize=new Size(300,0);
        licenceStatus.ForeColor=Ink;licenceStatus.MaximumSize=new Size(570,0);
        switches.BorderStyle=BorderStyle.None;
        switches.FormattingEnabled=true;
        switches.Format+=(_,e)=> { if(e.ListItem is ShopModules value) e.Value=ModuleLabel(value); };
        switches.Height=252;
        switches.BackColor=Color.White;
        commission.Text="Create test installation";login.Text="Sign in";
        save.Text="Create business";listShops.Text="Businesses && modules";
        licencePage.Text="Software licence";logout.Text="Sign out";
        newShop.Text="New business";refreshLicence.Text="Refresh status";
    }

    private void NavButton(Button button, bool selected)
    {
        button.BackColor=selected?Color.FromArgb(32,81,154):Navy;
        button.FlatAppearance.MouseOverBackColor=Color.FromArgb(32,81,154);button.FlatAppearance.MouseDownBackColor=Color.FromArgb(41,75,120);
        button.ForeColor=Color.White;button.Width=Px(182);button.Margin=new Padding(0,3,0,3);
        button.TextAlign=ContentAlignment.MiddleLeft;button.Padding=new Padding(10,0,0,0);
        navigation.Controls.Add(button);
    }

    private FlowLayoutPanel Page(string title)
    {
        ClearFieldError();headingTimer.Stop();ClearProductControls();
        // Reparent the existing fields and event-bound controls; dispose only temporary layout.
        foreach(var control in Reusable()) control.Parent?.Controls.Remove(control);
        foreach(Control old in body.Controls.Cast<Control>().ToArray()) old.Dispose();
        foreach(Control old in footer.Controls.Cast<Control>().ToArray()) old.Dispose();
        footer.Visible=false;
        contentHost.RowStyles[1].Height=0;
        foreach(Control old in navigation.Controls.Cast<Control>().ToArray()) old.Dispose();
        shell.ColumnStyles[0].Width=Px(signedIn||preview is not null?222:310);
        navigation.Controls.Add(new Label { Text="BusinessLite",ForeColor=Color.White,AutoSize=true,
            Font=new Font("Segoe UI",18,FontStyle.Bold),Margin=new Padding(4,0,0,2) });
        navigation.Controls.Add(new Label { Name="FrameworkLabel", Text="WinForms edition", AutoSize=true,
            Font=new Font("Segoe UI",10,FontStyle.Bold),ForeColor=Color.FromArgb(94,234,212),Margin=new Padding(4,2,0,8) });
        workspace.ForeColor=Color.FromArgb(203,213,225);workspace.Text=signedIn?"DEVELOPER WORKSPACE":ownerMode?"OWNER WORKSPACE":"OFFLINE RETAIL SOFTWARE";
        navigation.Controls.Add(workspace);
        if(signedIn)
        {
            NavButton(newShop,title=="New business");
            NavButton(listShops,title=="Businesses & modules");
            NavButton(licencePage,title=="Software licence");
            NavButton(logout,false);
            navigation.Controls.Add(new Label { Text="LOCAL INSTALLATION\nDevelopment build",AutoSize=true,
                ForeColor=Color.FromArgb(203,213,225),Margin=new Padding(4,26,0,0) });
        }
        else if(ownerMode)
        {
            if(preview is not null)
            {
                navigation.Controls.Add(new Label {Text=preview.BusinessName+"\n"+preview.LocationName,AutoSize=true,
                    MaximumSize=new Size(Px(180),0),BackColor=Color.FromArgb(28,52,85),ForeColor=Color.White,
                    Padding=new Padding(10),Margin=new Padding(0,8,0,12),UseMnemonic=false});
                navigation.Controls.Add(new Label {Text="MASTERS",AutoSize=true,ForeColor=Color.FromArgb(203,213,225),
                    Font=new Font("Segoe UI",9,FontStyle.Bold),Margin=new Padding(10,6,0,4)});
                NavButton(productsNav,title is "Products" or "New product" or "Edit selling price");
                NavButton(ownerSwitch,false);
            }
            NavButton(ownerBack,false);
        }
        else
        {
            navigation.Controls.Add(new Label { Text="Your business.\nYour data.\nAlways local.",AutoSize=true,
                ForeColor=Color.White,Font=new Font("Segoe UI",20,FontStyle.Bold),Margin=new Padding(4,32,0,0) });
            navigation.Controls.Add(new Label { Text="Private, offline Windows workspace",AutoSize=true,
                MaximumSize=new Size(240,0),ForeColor=Color.FromArgb(203,213,225),Margin=new Padding(4,20,0,0) });
        }
        var panel=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,
            WrapContents=false,AutoScroll=true,Padding=new Padding(20),BackColor=Canvas };
        body.Controls.Add(panel);
        panel.Controls.Add(new Label { Text=signedIn?"SETTINGS  /  "+title.ToUpperInvariant():preview is not null?"WORKSPACE  /  "+title.ToUpperInvariant():"SECURE LOCAL ACCESS",
            AutoSize=true,UseMnemonic=false,ForeColor=Muted,Font=new Font("Segoe UI",9,FontStyle.Bold),Margin=new Padding(0,0,0,8) });
        var heading=new Label { Text=title,UseMnemonic=false,AutoSize=true,ForeColor=Ink,
            Font=new Font("Segoe UI",preview is not null?20:24,FontStyle.Bold),Margin=new Padding(0,0,0,6) };
        panel.Controls.Add(heading);AnimateHeading(heading);
        panel.Controls.Add(new Label { Text=signedIn?"Configure your installation and business settings.":ownerMode?(preview is not null?preview.BusinessName+"  /  "+preview.LocationName+"  •  Development":"Owner access • development preview only"):"Sign in with your installation-specific developer account.",
            AutoSize=true,ForeColor=Muted,MaximumSize=new Size(620,0),Margin=new Padding(0,0,0,12) });
        status.Text="";
        return panel;
    }

    private FlowLayoutPanel Card(string title, string detail, int width=330)
    {
        var card=new FlowLayoutPanel { FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,
            AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new Size(width,0),Tag=width,Padding=new Padding(14),
            Margin=new Padding(0,0,12,12),BackColor=Color.White };
        card.Controls.Add(new Label { Text=title,AutoSize=true,ForeColor=Ink,Font=new Font("Segoe UI",13,FontStyle.Bold),Margin=new Padding(0,0,0,4) });
        card.Controls.Add(new Label { Text=detail,AutoSize=true,MaximumSize=new Size(width-28,0),ForeColor=Muted,Margin=new Padding(0,0,0,6) });
        return card;
    }

    private static void Field(FlowLayoutPanel panel,string name,Control input,int width=294)
    {
        panel.Controls.Add(new Label { Text=name,AutoSize=true,ForeColor=Ink,
            Font=new Font("Segoe UI",9,FontStyle.Bold),Margin=new Padding(0,5,0,4) });
        input.AccessibleName=name;input.TabIndex=panel.Controls.Count;
        input.Tag=width;input.Width=width;input.Margin=new Padding(0,0,0,4);
        panel.Controls.Add(input);
    }

    private FlowLayoutPanel Row()
        => new() { AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.LeftToRight,WrapContents=true,Tag="row",MaximumSize=new Size(Math.Max(320,body.ClientSize.Width-60),0),Margin=Padding.Empty };

    private static void Primary(FlowLayoutPanel panel,Button button)
    {
        button.BackColor=Teal;button.ForeColor=Color.White;
        button.FlatAppearance.MouseOverBackColor=Color.FromArgb(32,81,154);button.FlatAppearance.MouseDownBackColor=Color.FromArgb(19,59,126);
        button.TextAlign=ContentAlignment.MiddleCenter;button.Padding=Padding.Empty;
        panel.Controls.Add(button);
    }

    private void Actions(params Button[] buttons)
    {
        var row=new FlowLayoutPanel { AutoSize=false,FlowDirection=FlowDirection.LeftToRight,WrapContents=true,Margin=Padding.Empty };
        foreach(var button in buttons)
        {
            button.Margin=new Padding(0,2,8,2);
            Primary(row,button);
        }
        footer.Controls.Add(row);
        status.Margin=new Padding(0,4,0,0);
        footer.Controls.Add(status);
        footer.Visible=true;
        FitPage();
    }

    // Adjust only the current layout; never rebuild a page or discard entered values on resize.
    private int Px(int value) => (int)Math.Round(value*DeviceDpi/96.0);

    private void FitWorkArea()
    {
        var area=Screen.FromControl(this).WorkingArea;
        MinimumSize=new Size(Math.Min(Px(640),area.Width),Math.Min(Px(460),area.Height));
        Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
        Location=new Point(Math.Clamp(Left,area.Left,Math.Max(area.Left,area.Right-Width)),
            Math.Clamp(Top,area.Top,Math.Max(area.Top,area.Bottom-Height)));
    }

    private void FitPage()
    {
        if(fitting || body.Controls.Count!=1 || body.Controls[0] is not FlowLayoutPanel page || body.ClientSize.Width<100) return;
        fitting=true;
        try
        {
            page.SuspendLayout();
            int loginInset=signedIn||preview is not null ? Px(20) : Math.Max(Px(20),(body.ClientSize.Width-Px(460))/2);
            page.Padding=new Padding(loginInset,Px(signedIn||preview is not null?20:36),Px(20),Px(20));
            int available=Math.Max(Px(180),body.ClientSize.Width-loginInset-Px(36));
            FitChildren(page,available);
            if(productGrid.Parent is not null) productGrid.Height=Math.Max(Px(180),body.ClientSize.Height-Px(195));
            if(footer.Visible) FitFooter();
        }
        finally {page.ResumeLayout(true);fitting=false;}
    }

    // Footer size is reserved explicitly instead of relying on the table AutoSize row
    // to infer a height from a nested wrapping, auto-sized flow panel.
    private void FitFooter()
    {
        if(footer.Controls.Count!=2 || footer.Controls[0] is not FlowLayoutPanel row) return;
        int available=Math.Max(1,contentHost.ClientSize.Width-footer.Padding.Horizontal-4);
        int rowHeight=0, lineHeight=0, occupied=0;
        row.SuspendLayout();
        try
        {
            row.Width=available;
            foreach(Button button in row.Controls.OfType<Button>())
            {
                button.Width=Math.Min(Px(190),Math.Max(1,available-button.Margin.Horizontal));
                int width=button.Width+button.Margin.Horizontal;
                int height=button.Height+button.Margin.Vertical;
                if(occupied>0 && occupied+width>available)
                {
                    rowHeight+=lineHeight;occupied=0;lineHeight=0;
                }
                occupied+=width;lineHeight=Math.Max(lineHeight,height);
            }
            row.Height=rowHeight+lineHeight;
            status.MaximumSize=new Size(available,0);
            int statusHeight=string.IsNullOrEmpty(status.Text)?0:status.GetPreferredSize(new Size(available,0)).Height+status.Margin.Vertical;
            contentHost.RowStyles[1].Height=footer.Padding.Vertical+row.Height+statusHeight+6;
        }
        finally { row.ResumeLayout(true); }
        footer.PerformLayout();
        contentHost.PerformLayout();
    }

    private void FitChildren(FlowLayoutPanel parent,int available)
    {
        foreach(Control child in parent.Controls)
        {
            if(child is FlowLayoutPanel group)
            {
                if(group.Tag is int preferred)
                {
                    int width=Math.Min(Px(preferred),Math.Max(Px(180),available-group.Margin.Horizontal));
                    group.MinimumSize=Size.Empty;group.MaximumSize=new Size(width,0);
                    group.MinimumSize=new Size(width,0);
                    FitChildren(group,Math.Max(Px(140),width-group.Padding.Horizontal));
                }
                else
                {
                    group.MaximumSize=new Size(Math.Max(Px(140),available-group.Margin.Horizontal),0);
                    FitChildren(group,Math.Max(Px(140),available-group.Margin.Horizontal-group.Padding.Horizontal));
                }
            }
            else if(child is Label label)
                label.MaximumSize=new Size(Math.Max(Px(120),available-child.Margin.Horizontal),0);
            else if(child.Tag is int requested)
                child.Width=Math.Min(Px(requested),Math.Max(Px(120),available-child.Margin.Horizontal));
        }
    }

    private Control? invalidField;
    private void ClearFieldError()
    {
        if(invalidField is not null)
        {
            invalidField.BackColor=Color.White;
            invalidField=null;
        }
        status.ForeColor=Ink;
    }

    private bool Invalid(Control field,string message)
    {
        ClearFieldError();
        invalidField=field;
        field.BackColor=Color.FromArgb(254,226,226);
        status.ForeColor=Color.FromArgb(185,28,28);
        status.Text=message;
        if(body.Controls.Count==1 && body.Controls[0] is ScrollableControl scroll)
            scroll.ScrollControlIntoView(field);
        field.Focus();
        return false;
    }

    private bool ValidateLogin(bool fresh)
    {
        ClearFieldError();
        if(string.IsNullOrWhiteSpace(username.Text)) return Invalid(username,"Enter the developer username.");
        if(password.Text.Length==0) return Invalid(password,"Enter the developer password.");
        if(fresh && password.Text.Length<12) return Invalid(password,"Choose a developer password with at least 12 characters.");
        if(fresh && string.IsNullOrWhiteSpace(developerName.Text)) return Invalid(developerName,"Enter the developer display name.");
        return true;
    }

    private bool ValidateBusiness()
    {
        ClearFieldError();
        if(string.IsNullOrWhiteSpace(business.Text)) return Invalid(business,"Enter the business name.");
        if(string.IsNullOrWhiteSpace(type.Text)) return Invalid(type,"Enter the business type.");
        if(profile.SelectedItem is not ShopProfile) return Invalid(profile,"Select a business profile.");
        if(string.IsNullOrWhiteSpace(owner.Text)) return Invalid(owner,"Enter the owner username.");
        if(!existingOwner.Checked && string.IsNullOrWhiteSpace(ownerName.Text))
            return Invalid(ownerName,"Enter the owner display name.");
        if(ownerPassword.Text.Length==0) return Invalid(ownerPassword,"Enter the owner password.");
        if(!existingOwner.Checked && ownerPassword.Text.Length<12)
            return Invalid(ownerPassword,"Choose an owner password with at least 12 characters.");
        if(password.Text.Length==0) return Invalid(password,"Enter the developer password.");
        return true;
    }

    // Native traversal follows the visual order of each container, including nested cards.
    private static void OrderTabs(Control container)
    {
        for(int i=0;i<container.Controls.Count;i++)
        {
            Control child=container.Controls[i];child.TabIndex=i;
            if(child is Panel)
            {
                child.TabStop=false;
                OrderTabs(child);
            }
            else if(child is Label) child.TabStop=false;
        }
    }

    private void PrepareKeyboard(Control first)
    {
        OrderTabs(shell);
        if(Visible) first.Focus();
    }

    private void AssertTab(Control from,Control to,bool forward)
    {
        if(!from.Focus() || !SelectNextControl(from,forward,true,true,true) || !to.Focused)
            throw new Exception("Native tab traversal failed: "+from.AccessibleName+" -> "+to.AccessibleName);
    }

    private void LoginPage()
    {
        signedIn=false;developer="";ownerMode=false;ownerSession?.Dispose();ownerSession=null;preview=null;ownerBusinesses.Items.Clear();password.Clear();ownerPassword.Clear();licenceKey.Clear();
        bool fresh=!File.Exists(path);
        var panel=Page(fresh?"Set up your installation":"Welcome back");
        var card=Card(fresh?"First-time setup":"Developer sign in",
            fresh?"Create a new local test database. Existing databases are never replaced.":"Enter your developer credentials to manage this installation.",440);
        Field(card,"Username",username,400);Field(card,"Password",password,400);
        if(fresh)
        {
            Field(card,"Developer display name",developerName,400);
            Primary(card,commission);
        }
        else { Primary(card,login);Primary(card,ownerEntry); }
        card.Controls.Add(status);panel.Controls.Add(card);
        panel.Controls.Add(new Label { Text="Development environment  •  No live billing",AutoSize=true,ForeColor=Muted });
        AcceptButton=fresh?commission:login;FitPage();
        PrepareKeyboard(username);
    }

    private void OwnerLoginPage()
    {
        if(signedIn || !File.Exists(path)) return;
        ownerMode=true;ownerSession?.Dispose();ownerSession=null;preview=null;ownerBusinesses.Items.Clear();
        username.Clear();password.Clear();ownerPassword.Clear();licenceKey.Clear();
        var panel=Page("Owner sign in");
        var card=Card("Welcome to your shop","Sign in with your business owner account.",440);
        Field(card,"Owner username",username,400);Field(card,"Password",password,400);
        Primary(card,ownerLogin);card.Controls.Add(status);panel.Controls.Add(card);
        AcceptButton=ownerLogin;FitPage();PrepareKeyboard(username);
    }

    private void OwnerSignIn()
    {
        if(!ownerMode || signedIn || ownerSession is not null) return;
        ClearFieldError();
        if(string.IsNullOrWhiteSpace(username.Text)) { Invalid(username,"Enter the owner username.");return; }
        if(password.Text.Length==0) { Invalid(password,"Enter the owner password.");return; }
        try
        {
            ownerSession=OwnerAccess.SignIn(path,username.Text,password.Text);
            ShowOwnerSelection();
        }
        catch { OwnerLoginPage();status.Text="Owner access denied or unavailable."; }
        finally { password.Clear(); }
    }

    private void ShowOwnerSelection()
    {
        if(!ownerMode || signedIn || ownerSession is null) return;
        try
        {
            var rows=ownerSession.ListBusinesses();
            preview=null;
            var panel=Page("Select your business");
            var card=Card("Your businesses","Select an authorized shop and location. No password re-entry required.",440);
            ownerBusinesses.Items.Clear();ownerBusinesses.Items.AddRange(rows.Cast<object>().ToArray());
            ownerBusinesses.SelectedIndex=0;
            Field(card,"Business and location",ownerBusinesses,400);
            panel.Controls.Add(card);
            Actions(ownerSelect);AcceptButton=ownerSelect;PrepareKeyboard(ownerBusinesses);
        }
        catch { OwnerLoginPage();status.Text="Owner access denied or unavailable."; }
        finally { password.Clear(); }
    }

    private void OpenOwnerBusiness()
    {
        if(!ownerMode || signedIn || ownerSession is null) return;
        ClearFieldError();
        if(ownerBusinesses.SelectedItem is not OwnerBusinessPreview shop) { Invalid(ownerBusinesses,"Select a business.");return; }
        try
        {
            preview=ownerSession.SelectBusiness(shop.BusinessId,shop.LocationId);
            var selected=preview;
            ownerBusinesses.Items.Clear();
            var panel=Page("Owner dashboard");
            var card=Card(selected.BusinessName,selected.BusinessType+" • "+selected.LocationName,440);
            card.Controls.Add(new Label { Text="Owner: "+selected.OwnerName,AutoSize=true,ForeColor=Ink,MaximumSize=new Size(400,0) });
            card.Controls.Add(new Label { Text="Business #"+selected.BusinessId+"  |  "+selected.Currency,AutoSize=true,ForeColor=Muted });
            card.Controls.Add(new Label { Text="Billing disabled — setup and licence acceptance required.",AutoSize=true,ForeColor=Ink,MaximumSize=new Size(400,0) });
            panel.Controls.Add(card);
            var enabled=Card("Configured modules","Read-only configuration preview. No transactions available.",440);
            enabled.Controls.Add(new Label {Text="Products • Standard units available for staging; POS not yet available",AutoSize=true,ForeColor=Muted,MaximumSize=new Size(400,0)});
            foreach(ShopModules flag in Enum.GetValues<ShopModules>())
                if(flag!=ShopModules.None && selected.Modules.HasFlag(flag))
                    enabled.Controls.Add(new Label {Text=ModuleLabel(flag),AutoSize=true,ForeColor=Ink});
            panel.Controls.Add(enabled);
            AcceptButton=null;FitPage();PrepareKeyboard(ownerBack);
        }
        catch { OwnerLoginPage();status.Text="Owner access denied or unavailable."; }
        finally { password.Clear(); }
    }

    private void Commission()
    {
        if(!ValidateLogin(true)) return;
        try
        {
            DeveloperSetup.Commission(path,username.Text,developerName.Text,password.Text);
            LoginPage(); status.Text="New test database initialized. Sign in.";
        }
        catch { status.Text="Initialization failed. Existing data was not replaced."; }
        finally { password.Clear(); }
    }

    private void Login()
    {
        if(!ValidateLogin(false)) return;
        try
        {
            if (!DeveloperSetup.VerifyDeveloper(path,username.Text,password.Text))
            { status.Text="Login denied. Check credentials or temporary lockout."; return; }
            developer=username.Text; signedIn=true; BusinessPage();
        }
        catch(Exception ex) { ReportTestError(ex); LoginPage(); status.Text="Login unavailable. Check database and input."; }
        finally { password.Clear(); }
    }

    private void BusinessPage()
    {
        var panel=Page("New business");AcceptButton=save;
        business.Clear();type.Clear();owner.Clear();ownerName.Clear();ownerPassword.Clear();
        password.Clear();licenceKey.Clear();
        var row=Row();var details=Card("01   Business details","Choose a profile for the shop.");
        Field(details,"Business name",business);Field(details,"Business type",type);Field(details,"Business profile",profile);
        if(profile.SelectedItem is not ShopProfile) profile.SelectedIndex=0;
        modules.Text=DeveloperSetup.ProfileDescription((ShopProfile)profile.SelectedItem!);
        details.Controls.Add(new Label { Text="Enabled by this profile",AutoSize=true,Font=new Font("Segoe UI",9,FontStyle.Bold),ForeColor=Ink });
        details.Controls.Add(modules);row.Controls.Add(details);
        var account=Card("02   Owner account","Create an account or authorize an existing owner.");
        existingOwner.Checked=false;account.Controls.Add(existingOwner);
        Field(account,"Owner username",owner);Field(account,"Owner display name",ownerName);
        Field(account,"Owner password (12+ characters)",ownerPassword);
        row.Controls.Add(account);panel.Controls.Add(row);
        var confirmation=Card("03   Confirm and save","Enter the developer password to save or open another protected page.",672);
        Field(confirmation,"Developer password",password,294);
        panel.Controls.Add(confirmation);Actions(save);PrepareKeyboard(business);
    }

    private void Save()
    {
        if(!signedIn || !ValidateBusiness()) return;
        try
        {
            long id=DeveloperSetup.StageBusiness(path,developer,password.Text,business.Text,type.Text,
                (ShopProfile)profile.SelectedItem!,owner.Text,ownerName.Text,ownerPassword.Text,existingOwner.Checked);
            status.Text=$"Business {id} saved — setup incomplete; billing disabled.";
        }
        catch(UnauthorizedAccessException) { LoginPage(); status.Text="Developer authentication failed."; }
        catch { status.Text="Setup failed. No partial business was saved."; }
        finally { password.Clear(); ownerPassword.Clear(); }
    }

    private void ListShops()
    {
        if(!signedIn) return;
        if(!RequirePasswordInput()) return;
        try
        {
            var rows=DeveloperSetup.ListStagedBusinesses(path,developer,password.Text);
            var panel=Page("Businesses & modules");AcceptButton=saveModules;
            var row=Row();var left=Card("01   Select business","Only unused staged businesses are editable.");
            Field(left,"Business",shops);SetShops(rows);
            left.Controls.Add(new Label {Text="Products, Units and POS are always enabled.",AutoSize=true,MaximumSize=new Size(294,0),ForeColor=Muted});
            Field(left,"Optional modules",switches);LoadModules();row.Controls.Add(left);
            var right=Card("02   Confirm changes","Both developer and business owner approval are required.");
            Field(right,"Owner username",owner);Field(right,"Owner password",ownerPassword);
            Field(right,"Developer password",password);
            row.Controls.Add(right);panel.Controls.Add(row);Actions(saveModules);PrepareKeyboard(shops);
        }
        catch(Exception ex) { ReportTestError(ex); status.Text="Business list unavailable. Confirm developer password."; }
        finally { password.Clear();ownerPassword.Clear(); }
    }

    private void SetShops(List<StagedShop> rows,long? selectedId=null)
    {
        shops.Items.Clear();shops.Items.AddRange(rows.Cast<object>().ToArray());
        if(rows.Count>0) shops.SelectedIndex=selectedId.HasValue ? rows.FindIndex(x=>x.Id==selectedId.Value) : 0;
    }

    private void LoadModules()
    {
        switches.Items.Clear();
        if(shops.SelectedItem is not StagedShop shop) return;
        foreach(ShopModules flag in Enum.GetValues<ShopModules>())
            if(flag!=ShopModules.None) switches.Items.Add(flag,shop.Modules.HasFlag(flag));
    }

    private void SaveModules()
    {
        if(!signedIn) return;
        ClearFieldError();
        if(shops.SelectedItem is not StagedShop shop) { Invalid(shops,"Select a staged business.");return; }
        if(string.IsNullOrWhiteSpace(owner.Text)) { Invalid(owner,"Enter the owner username.");return; }
        if(ownerPassword.Text.Length==0) { Invalid(ownerPassword,"Enter the owner password.");return; }
        if(password.Text.Length==0) { Invalid(password,"Enter the developer password.");return; }
        try
        {
            ShopModules flags=ShopModules.None;
            foreach(ShopModules flag in switches.CheckedItems) flags|=flag;
            DeveloperSetup.SaveStagedModules(path,developer,password.Text,shop.Id,shop.Revision,flags,owner.Text,ownerPassword.Text);
            // Re-read persisted revision using the same fresh developer credentials.
            SetShops(DeveloperSetup.ListStagedBusinesses(path,developer,password.Text),shop.Id);
            LoadModules();status.Text="Modules saved.";
        }
        catch { status.Text="Module save denied. Check credentials, dependencies or refresh the business list."; }
        finally { password.Clear();ownerPassword.Clear(); }
    }

    private void LicencePage()
    {
        if (!signedIn) return;
        if (!RequirePasswordInput() || !ConfirmLicenceAccess()) return;
        var panel=Page("Software licence");AcceptButton=activateLicence;
        ownerPassword.Clear();licenceKey.Clear();
        var deviceCard=Card("01   Device & validity","The licence is bound to this Windows device. No online activation.",640);
        Field(deviceCard,"Computer ID (read only)",computerId,600);
        deviceCard.Controls.Add(licenceStatus);panel.Controls.Add(deviceCard);
        var activationCard=Card("02   Activate or renew","Paste the signed licence from the authorised issuer. Expiry cannot be edited.",640);
        Field(activationCard,"Signed licence key",licenceKey,580);licenceKey.Height=78;
        Field(activationCard,"Developer password",password,294);
        panel.Controls.Add(activationCard);Actions(activateLicence,refreshLicence);
        ShowLicence(licence.Check());FitPage();PrepareKeyboard(licenceKey);
    }

    private bool RequirePasswordInput()
    {
        if(password.Text.Length>0) return true;
        return Invalid(password,"Enter the developer password on this page to continue.");
    }

    private bool ConfirmLicenceAccess()
    {
        try
        {
            if (signedIn && DeveloperSetup.VerifyDeveloper(path,developer,password.Text)) return true;
            status.Text="Developer authentication failed.";
        }
        catch { status.Text="Developer authentication unavailable."; }
        finally { password.Clear(); }
        return false;
    }

    private void ShowLicence(LicenceStatus result)
    {
        try { computerId.Text=licence.ComputerId; }
        catch { computerId.Text="Device not provisioned"; }
        licenceStatus.Text="Status: "+result.Status+" | Expiry (UTC): "+
            (result.ExpiresUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
    }

    private void LicenceAction(bool activate)
    {
        ClearFieldError();
        if(password.Text.Length==0) { Invalid(password,"Enter the developer password.");return; }
        if(activate && string.IsNullOrWhiteSpace(licenceKey.Text)) { Invalid(licenceKey,"Paste the signed licence key.");return; }
        if (!ConfirmLicenceAccess()) { licenceKey.Clear(); return; }
        try
        {
            var result=activate ? licence.Activate(licenceKey.Text.Trim()) : licence.Check();
            ShowLicence(result);
            status.Text=result.IsValid ? "Licence verified. Business setup is still required." : "Licence not valid; billing remains disabled.";
        }
        finally { licenceKey.Clear(); }
    }

    private void ReportTestError(Exception ex)
    {
        if(!test) return;
        string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if(string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        File.AppendAllText(Path.Combine(output,"diagnostics.txt"),ex.GetType().Name+"\n"+ex.Message+"\n"+ex.StackTrace+"\n");
    }

    private void CaptureScreen(string name)
    {
        CaptureAtCurrentSize(name);
        if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE"))) return;
        var original=Size;
        try
        {
            Size=new Size(Px(800),Px(600));PerformLayout();FitPage();
            CaptureAtCurrentSize(name+"-compact");
            Size=new Size(Px(680),Px(500));PerformLayout();FitPage();
            CaptureAtCurrentSize(name+"-narrow");
        }
        finally {Size=original;PerformLayout();FitPage();}
    }

    private void CaptureAtCurrentSize(string name)
    {
        string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if(string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        PerformLayout();Application.DoEvents();
        File.AppendAllText(Path.Combine(output,"display-metrics.txt"),$"{name}; dpi={DeviceDpi}; window={Width}x{Height}; client={ClientSize.Width}x{ClientSize.Height}; workArea={Screen.FromControl(this).WorkingArea.Width}x{Screen.FromControl(this).WorkingArea.Height}\n");
        if(!Text.Contains("WinForms") || navigation.Controls["FrameworkLabel"] is not Label edition ||
            edition.Text!="WinForms edition" || !edition.Visible)
            throw new Exception("WinForms identity label missing: "+name);
        // Render the client shell rather than the form's non-client title bar.
        shell.PerformLayout();contentHost.PerformLayout();footer.PerformLayout();shell.Refresh();
        using var bitmap=new Bitmap(shell.ClientSize.Width,shell.ClientSize.Height);
        shell.DrawToBitmap(bitmap,new Rectangle(Point.Empty,shell.ClientSize));
        bitmap.Save(Path.Combine(output,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        if(signedIn || name.StartsWith("09-") || name.StartsWith("10-") || name.StartsWith("11-"))
        {
            // Visible can be true for detached controls; explicitly verify each screen.
            Button[] required=name.StartsWith("03-") ? [save] :
                name.StartsWith("04-") ? [saveModules] :
                name.StartsWith("05-") ? [activateLicence,refreshLicence] :
                name.StartsWith("09-") ? [productAdd,productEdit] :
                name.StartsWith("10-") || name.StartsWith("11-") ? [productSave,productCancel] :
                throw new InvalidOperationException("Unknown signed-in capture: "+name);
            var actual=footer.Controls.OfType<FlowLayoutPanel>().SelectMany(row=>row.Controls.OfType<Button>()).ToArray();
            if(!footer.Visible || status.Parent!=footer || actual.Length!=required.Length ||
                required.Any(button=>!actual.Contains(button) || !button.Visible))
                throw new Exception("Wrong or missing persistent actions: "+name);
            var viewport=shell.RectangleToScreen(shell.ClientRectangle);
            var area=footer.RectangleToScreen(footer.ClientRectangle);
            var bodyArea=body.RectangleToScreen(body.ClientRectangle);
            File.AppendAllText(Path.Combine(output,"layout-bounds.txt"),$"{name}: viewport={viewport}; body={bodyArea}; footer={area}\n");
            if(!viewport.Contains(area) || bodyArea.IntersectsWith(area))
                throw new Exception("Footer overlaps form body or exceeds viewport: "+name);
            foreach(var button in required)
            {
                var bounds=button.RectangleToScreen(button.ClientRectangle);
                File.AppendAllText(Path.Combine(output,"layout-bounds.txt"),$"{name}: {button.Text}; action={bounds}\n");
                if(!area.Contains(bounds) || !viewport.Contains(bounds) || bounds.Width<=0 || bounds.Height<=0)
                    throw new Exception("Action outside visible footer: "+name+" "+button.Text);
                var local=shell.RectangleToClient(bounds);
                int pixels=0,matching=0;
                for(int y=local.Top+4;y<local.Bottom-4;y+=3)
                    for(int x=local.Left+4;x<local.Right-4;x+=3)
                    {
                        var pixel=bitmap.GetPixel(x,y);pixels++;
                        if(Math.Abs(pixel.R-Teal.R)<=8 && Math.Abs(pixel.G-Teal.G)<=8 && Math.Abs(pixel.B-Teal.B)<=8)
                            matching++;
                    }
                File.AppendAllText(Path.Combine(output,"layout-bounds.txt"),$"{name}: {button.Text}; rendered accent samples={matching}/{pixels}\n");
                if(pixels==0 || matching*5<pixels)
                    throw new Exception("Action geometry is valid but button did not render: "+name+" "+button.Text);
            }
        }
    }


    private async void TestFlow()
    {
        try
        {
            string secret="Test-"+Guid.NewGuid().ToString("N");
            username.Text="developer"; developerName.Text="Test Developer"; password.Text=secret;
            password.Clear();CaptureScreen("01-initial-setup");password.Text=secret;
            commission.PerformClick();
            CaptureScreen("02-login");
            AssertTab(username,password,true);AssertTab(password,username,false);
            if(AcceptButton!=login) throw new Exception("Login default action missing");
            username.Clear();password.Text="wrong";login.PerformClick();
            if(signedIn || invalidField!=username || !status.Text.Contains("username")) throw new Exception("Required login field not highlighted");
            username.Text="developer";password.Text="wrong"; login.PerformClick();
            if(signedIn) throw new Exception("Wrong login accepted");
            password.Text=secret; login.PerformClick();
            if(!signedIn || !business.Visible || !save.Visible || profile.SelectedItem is not ShopProfile) throw new Exception("Business setup controls missing after login");
            AssertTab(business,type,true);AssertTab(type,business,false);
            if(AcceptButton!=save) throw new Exception("Business default action missing");
            ProcessDialogKey(Keys.Enter);
            if(invalidField!=business || !status.Text.Contains("business name")) throw new Exception("Required business field not highlighted");
            business.Text="Snack Shop";save.PerformClick();
            if(invalidField!=type || business.Text!="Snack Shop") throw new Exception("Validation lost input");
            ClearFieldError();status.Text="";
            business.Text="Snack Shop";CaptureScreen("03-business-setup");
            if(business.Text!="Snack Shop") throw new Exception("Resize lost business input");
            business.Text="Snack Shop"; type.Text="Counter"; owner.Text="owner"; ownerName.Text="Owner";
            ownerPassword.Text=secret; profile.SelectedItem=ShopProfile.BillingOnly; password.Text=secret;
            var normalSize=Size;
            Size=new Size(800,600);PerformLayout();FitPage();
            save.PerformClick();
            Size=normalSize;PerformLayout();FitPage();
            if(!status.Text.Contains("saved")) throw new Exception("Setup failed");
            using var db=LocalDatabase.Open(path);
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT COUNT(*) FROM Businesses WHERE SetupComplete=0 AND InventoryEnabled=0;";
            if(Convert.ToInt64(cmd.ExecuteScalar())!=1) throw new Exception("Staged business missing");
            listShops.PerformClick();
            if(!status.Text.Contains("Enter the developer password")) throw new Exception("Navigation prompt missing");
            password.Text=secret;listShops.PerformClick();
            if(shops.SelectedItem is not StagedShop) throw new Exception("Business navigation failed");
            if(AcceptButton!=saveModules) throw new Exception("Module default action missing");
            AssertTab(shops,switches,true);
            int discountIndex=switches.Items.IndexOf(ShopModules.Discount);
            if(discountIndex<0) throw new Exception("Discount switch missing");
            switches.SetItemChecked(discountIndex,true);
            owner.Text="owner";ownerPassword.Text=secret;password.Text=secret;saveModules.PerformClick();
            if(!status.Text.Contains("Modules saved") || shops.SelectedItem is not StagedShop changed || !changed.Modules.HasFlag(ShopModules.Discount))
                throw new Exception("Module UI persistence failed");
            CaptureScreen("04-modules");
            password.Text=secret; licencePage.PerformClick();
            CaptureScreen("05-licence");
            if(!licenceStatus.Text.Contains("StateMissing")) throw new Exception("Missing licence state not shown");
            if(AcceptButton!=activateLicence) throw new Exception("Licence default action missing");
            AssertTab(licenceKey,password,true);AssertTab(password,licenceKey,false);
            licenceKey.Text="invalid"; password.Text="wrong"; activateLicence.PerformClick();
            if(!status.Text.Contains("authentication failed") || licenceKey.Text.Length!=0)
                throw new Exception("Licence reauthentication failed");
            licenceKey.Text="invalid"; password.Text=secret; activateLicence.PerformClick();
            if(!licenceStatus.Text.Contains("StateMissing") || !status.Text.Contains("billing remains disabled") ||
                licenceKey.Text.Length!=0 || password.Text.Length!=0 ||
                File.Exists(Path.Combine(Path.GetDirectoryName(path)!,"licence.state")))
                throw new Exception("Unprovisioned activation accepted");
            logout.PerformClick();
            if(signedIn || password.Text.Length!=0) throw new Exception("Logout failed");
            // Synthetic second business belongs to another owner, never to this account.
            DeveloperSetup.StageBusiness(path,"developer",secret,"Other shop","Retail",ShopProfile.FullRetail,"other","Other",secret);
            DeveloperSetup.StageBusiness(path,"developer",secret,"Tea Shop","Counter",ShopProfile.BillingOnly,"owner","",secret,true);
            ownerEntry.PerformClick();CaptureScreen("06-owner-login");
            username.Text="developer";password.Text=secret;ownerLogin.PerformClick();
            if(!ownerMode || ownerSession is not null || !status.Text.Contains("denied")) throw new Exception("Developer entered owner mode");
            username.Text="owner";password.Text=secret;ownerLogin.PerformClick();
            if(!ownerMode || signedIn || ownerBusinesses.Items.Count!=2 || password.Text.Length!=0) throw new Exception("Owner selection isolation failed");
            CaptureScreen("07-owner-selection");
            ownerSelect.PerformClick();
            if(preview is null || preview.BusinessName!="Snack Shop" || signedIn || password.Text.Length!=0 ||
                navigation.Controls.Contains(newShop)) throw new Exception("Owner preview failed");
            CaptureScreen("08-owner-dashboard");
            productsNav.PerformClick();
            if(productGrid.Rows.Count!=0) throw new Exception("Unexpected initial products");
            productAdd.PerformClick();
            if(productName.Parent is null || productPrice.Parent is null || productName.Parent==productPrice.Parent ||
                !navigation.Controls.OfType<Label>().Any(label=>label.Text.Contains("Snack Shop")))
                throw new Exception("Business SaaS-inspired product layout missing.");
            if(productTrack.Parent is not null) throw new Exception("Inventory OFF shows tracking");
            productSave.PerformClick();await pendingProductAction;
            if(invalidField!=productName) throw new Exception("Product name validation missing");
            productName.Text="Samosa";productPrice.Text="10";productSku.Text="SN-1";productBarcode.Text="4006381333932";
            productSave.PerformClick();await pendingProductAction;
            if(invalidField!=productBarcode) throw new Exception("Invalid barcode not highlighted");
            productBarcode.Text="4006381333931";
            CaptureScreen("10-product-create");
            productSave.PerformClick();await pendingProductAction;
            if(productGrid.Rows.Count!=1) throw new Exception("Product create UI failed");
            CaptureScreen("09-products");
            if(lastOutcome!="success" || actionBusy || !shell.Enabled) throw new Exception("Success feedback or action restoration missing");
            productAdd.PerformClick();productName.Text="Duplicate";productPrice.Text="11";productSku.Text="SN-1";
            productSave.PerformClick();await pendingProductAction;
            if(lastOutcome!="failure" || productName.Text!="Duplicate" || actionBusy || !productSave.Enabled)
                throw new Exception("Failure popup or input retention missing");
            productCancel.PerformClick();
            if(productGrid.Rows.Count!=1) throw new Exception("Duplicate product was committed");
            productSearch.Text="missing";productFind.PerformClick();await pendingProductAction;
            if(productGrid.Rows.Count!=0) throw new Exception("Product search failed");
            productSearch.Text="SN-1";productFind.PerformClick();await pendingProductAction;
            if(productGrid.Rows.Count!=1) throw new Exception("Product SKU search failed");
            productSearch.Text="04006381333931";productFind.PerformClick();await pendingProductAction;
            if(productGrid.Rows.Count!=1) throw new Exception("Equivalent barcode UI search failed");
            productGrid.Rows[0].Selected=true;productEdit.PerformClick();
            productPrice.Text="12.50";CaptureScreen("11-product-price");
            productSave.PerformClick();await pendingProductAction;
            if(productGrid.Rows.Count!=1 || productGrid.Rows[0].Tag is not StagedProduct changedProduct || changedProduct.SellingPricePaise!=1250)
                throw new Exception("Product price UI failed");
            ownerSwitch.PerformClick();
            if(ownerBusinesses.Items.Count!=2 || password.Text.Length!=0) throw new Exception("Business switch list failed");
            ownerBusinesses.SelectedIndex=1;
            ownerSelect.PerformClick();
            if(preview?.BusinessName!="Tea Shop" || password.Text.Length!=0) throw new Exception("Passwordless authorized switch failed");
            productsNav.PerformClick();
            if(productGrid.Rows.Count!=0) throw new Exception("Other business catalogue leaked");
            var former=ownerSession;
            ownerBack.PerformClick();
            if(ownerMode || preview is not null || ownerSession is not null || ownerBusinesses.Items.Count!=0) throw new Exception("Owner logout failed");
            if(former is null || !former.IsExpired) throw new Exception("Owner session not invalidated");
            ExitCode=0;
        }
        catch(Exception ex) { ReportTestError(ex); ExitCode=1; }
        Close();
    }
}
