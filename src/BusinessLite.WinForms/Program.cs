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

internal sealed class SetupForm : Form
{
    private readonly string path;
    private readonly bool test;
    private readonly Panel body = new() { Dock = DockStyle.Fill, AutoScroll = true };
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
    private bool signedIn;
    private string developer = "";
    internal int ExitCode { get; private set; }

    internal SetupForm(string path, bool test)
    {
        this.path = path;
        this.test = test;
        licence = new OfflineLicense(Path.Combine(Path.GetDirectoryName(path)!, "licence.state"));
        Text = "BusinessLite | Developer setup (development only)";
        Width = 850; Height = 740; MinimumSize = new Size(660, 520);
        Font = new Font("Segoe UI", 10); BackColor = Color.FromArgb(244,246,250);
        var header = new Label { Text = "BusinessLite  /  Developer setup", Height = 60, Dock = DockStyle.Top,
            BackColor = Color.FromArgb(19,39,68), ForeColor = Color.White, Font = new Font("Segoe UI",16), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(20,0,0,0) };
        Controls.Add(body); Controls.Add(header);
        profile.DataSource = Enum.GetValues<ShopProfile>();
        profile.SelectedIndexChanged += (_,_) => modules.Text = DeveloperSetup.ProfileDescription((ShopProfile)profile.SelectedItem!);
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
        LoginPage();
        if (test) Shown += (_,_) => TestFlow();
    }

    private FlowLayoutPanel Page(string title)
    {
        body.Controls.Clear();
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, AutoScroll = true, Padding = new Padding(24), BackColor = Color.White };
        body.Controls.Add(panel);
        panel.Controls.Add(new Label { Text=title, AutoSize=true, Font=new Font("Segoe UI",15,FontStyle.Bold) });
        panel.Controls.Add(new Label { Text="Development only — no live billing or customer activation.", AutoSize=true });
        status.Text = "";
        return panel;
    }

    private static void Field(FlowLayoutPanel panel, string name, Control input)
    {
        panel.Controls.Add(new Label { Text=name, AutoSize=true, Margin=new Padding(3,8,3,0) });
        panel.Controls.Add(input);
    }

    private void LoginPage()
    {
        signedIn=false; developer=""; password.Clear(); ownerPassword.Clear(); licenceKey.Clear();
        var panel=Page("Developer login");
        Field(panel,"Username",username); Field(panel,"Password",password);
        if (!File.Exists(path))
        {
            Field(panel,"Developer display name",developerName);
            panel.Controls.Add(commission);
        }
        panel.Controls.Add(login); panel.Controls.Add(status);
    }

    private void Commission()
    {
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
        try
        {
            if (!DeveloperSetup.VerifyDeveloper(path,username.Text,password.Text))
            { status.Text="Login denied. Check credentials or temporary lockout."; return; }
            developer=username.Text; signedIn=true; BusinessPage();
        }
        catch { status.Text="Login unavailable. Check database and input."; }
        finally { password.Clear(); }
    }

    private void BusinessPage()
    {
        var panel=Page("Stage a new business");
        business.Clear(); type.Clear(); owner.Clear(); ownerName.Clear(); ownerPassword.Clear();
        Field(panel,"Business name",business); Field(panel,"Business type",type);
        Field(panel,"Profile",profile);
        modules.Text=DeveloperSetup.ProfileDescription((ShopProfile)profile.SelectedItem!);
        panel.Controls.Add(modules);
        existingOwner.Checked=false; panel.Controls.Add(existingOwner);
        Field(panel,"Owner username",owner); Field(panel,"Owner name",ownerName);
        Field(panel,"Owner password (12+ characters)",ownerPassword);
        Field(panel,"Confirm developer password",password);
        panel.Controls.Add(save); panel.Controls.Add(listShops); panel.Controls.Add(licencePage); panel.Controls.Add(logout); panel.Controls.Add(status);
    }

    private void Save()
    {
        if (!signedIn) return;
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
        try
        {
            var rows=DeveloperSetup.ListStagedBusinesses(path,developer,password.Text);
            var panel=Page("Existing staged businesses");
            Field(panel,"Business",shops); shops.DataSource=rows;
            Field(panel,"Optional modules (Products, Units, POS always on)",switches);
            LoadModules();
            Field(panel,"Owner username",owner); Field(panel,"Owner confirmation password",ownerPassword);
            Field(panel,"Confirm developer password",password);
            panel.Controls.Add(saveModules); panel.Controls.Add(newShop); panel.Controls.Add(licencePage); panel.Controls.Add(logout); panel.Controls.Add(status);
        }
        catch { status.Text="Business list unavailable. Confirm developer password."; }
        finally { password.Clear();ownerPassword.Clear(); }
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
        if(!signedIn || shops.SelectedItem is not StagedShop shop) return;
        try
        {
            ShopModules flags=ShopModules.None;
            foreach(ShopModules flag in switches.CheckedItems) flags|=flag;
            DeveloperSetup.SaveStagedModules(path,developer,password.Text,shop.Id,shop.Revision,flags,owner.Text,ownerPassword.Text);
            // Re-read persisted revision using the same fresh developer credentials.
            shops.DataSource=DeveloperSetup.ListStagedBusinesses(path,developer,password.Text);
            shops.SelectedItem=((List<StagedShop>)shops.DataSource).First(x=>x.Id==shop.Id);
            LoadModules();status.Text="Modules saved.";
        }
        catch { status.Text="Module save denied. Check credentials, dependencies or refresh the business list."; }
        finally { password.Clear();ownerPassword.Clear(); }
    }

    private void LicencePage()
    {
        if (!signedIn) return;
        if (!ConfirmLicenceAccess()) return;
        var panel=Page("Software licence");
        ownerPassword.Clear(); licenceKey.Clear();
        Field(panel,"Computer ID (read only)",computerId);
        Field(panel,"Signed licence key",licenceKey);
        panel.Controls.Add(licenceStatus);
        Field(panel,"Confirm developer password",password);
        panel.Controls.Add(activateLicence); panel.Controls.Add(refreshLicence);
        panel.Controls.Add(newShop); panel.Controls.Add(logout); panel.Controls.Add(status);
        ShowLicence(licence.Check());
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
        if (!ConfirmLicenceAccess()) { licenceKey.Clear(); return; }
        try
        {
            var result=activate ? licence.Activate(licenceKey.Text.Trim()) : licence.Check();
            ShowLicence(result);
            status.Text=result.IsValid ? "Licence verified. Business setup is still required." : "Licence not valid; billing remains disabled.";
        }
        finally { licenceKey.Clear(); }
    }

    private void TestFlow()
    {
        try
        {
            string secret="Test-"+Guid.NewGuid().ToString("N");
            username.Text="developer"; developerName.Text="Test Developer"; password.Text=secret;
            commission.PerformClick();
            password.Text="wrong"; login.PerformClick();
            if(signedIn) throw new Exception("Wrong login accepted");
            password.Text=secret; login.PerformClick();
            if(!signedIn) throw new Exception("Correct login denied");
            business.Text="Snack Shop"; type.Text="Counter"; owner.Text="owner"; ownerName.Text="Owner";
            ownerPassword.Text=secret; profile.SelectedItem=ShopProfile.BillingOnly; password.Text=secret;
            save.PerformClick();
            if(!status.Text.Contains("saved")) throw new Exception("Setup failed");
            using var db=LocalDatabase.Open(path);
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT COUNT(*) FROM Businesses WHERE SetupComplete=0 AND InventoryEnabled=0;";
            if(Convert.ToInt64(cmd.ExecuteScalar())!=1) throw new Exception("Staged business missing");
            password.Text=secret; licencePage.PerformClick();
            if(!licenceStatus.Text.Contains("StateMissing")) throw new Exception("Missing licence state not shown");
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
            ExitCode=0;
        }
        catch { ExitCode=1; }
        Close();
    }
}
