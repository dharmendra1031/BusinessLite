using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;
using BusinessLite.Core.Database;

namespace BusinessLite.Wpf;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool test = args.SequenceEqual(new[] {"--ui-test"});
        if (!test && !args.SequenceEqual(new[] {"--development"})) return 2;
        string folder = test
            ? Path.Combine(Path.GetTempPath(), "BusinessLite-Wpf-" + Guid.NewGuid())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BusinessLite-Development", "Wpf");
        Directory.CreateDirectory(folder);
        try
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
            var window=new SetupWindow(Path.Combine(folder,"Development.db"),test);
            app.Run(window);
            return window.ExitCode;
        }
        finally { if(test) Directory.Delete(folder,true); }
    }
}

internal sealed class SetupWindow : Window
{
    private readonly string path;
    private readonly StackPanel body=new() { Margin=new Thickness(24) };
    private readonly TextBlock status=new() { TextWrapping=TextWrapping.Wrap };
    private readonly TextBox username=new() { MaxLength=128 };
    private readonly PasswordBox password=new() { MaxLength=256 };
    private readonly TextBox developerName=new() { MaxLength=200 };
    private readonly TextBox business=new() { MaxLength=200 };
    private readonly TextBox type=new() { MaxLength=100 };
    private readonly TextBox owner=new() { MaxLength=128 };
    private readonly TextBox ownerName=new() { MaxLength=200 };
    private readonly PasswordBox ownerPassword=new() { MaxLength=256 };
    private readonly ComboBox profile=new();
    private readonly TextBlock modules=new() { TextWrapping=TextWrapping.Wrap };
    private readonly Button commission=new() { Content="Initialize NEW test database" };
    private readonly Button login=new() { Content="Developer login" };
    private readonly Button save=new() { Content="Save staged business" };
    private readonly Button logout=new() { Content="Logout" };
    private readonly CheckBox existingOwner=new() { Content="Use existing owner" };
    private readonly Button listShops=new() { Content="Existing businesses / modules" };
    private readonly ComboBox shops=new();
    private readonly StackPanel switches=new();
    private readonly Button saveModules=new() { Content="Save modules" };
    private readonly Button newShop=new() { Content="New business" };
    private readonly OfflineLicense licence;
    private readonly Button licencePage=new() { Content="Software licence" };
    private readonly TextBox computerId=new() { IsReadOnly=true };
    private readonly TextBox licenceKey=new() { AcceptsReturn=true, TextWrapping=TextWrapping.Wrap, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, MaxLength=65536 };
    private readonly TextBlock licenceStatus=new() { TextWrapping=TextWrapping.Wrap };
    private readonly Button activateLicence=new() { Content="Activate licence" };
    private readonly Button refreshLicence=new() { Content="Refresh status" };
    private bool signedIn;
    private string developer="";
    internal int ExitCode { get; private set; }

    internal SetupWindow(string path,bool test)
    {
        this.path=path;
        licence=new OfflineLicense(Path.Combine(Path.GetDirectoryName(path)!,"licence.state"));
        Title="BusinessLite | Developer setup (development only)";
        Width=850; Height=740; MinWidth=660; MinHeight=520; FontFamily=new FontFamily("Segoe UI"); FontSize=14;
        var root=new DockPanel { Background=Brushes.White };
        var header=new TextBlock { Text="BusinessLite  /  Developer setup", FontSize=22, Padding=new Thickness(20,16,0,16),
            Foreground=Brushes.White, Background=new SolidColorBrush(Color.FromRgb(19,39,68)) };
        DockPanel.SetDock(header,Dock.Top); root.Children.Add(header);
        root.Children.Add(new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        Content=root;
        profile.ItemsSource=Enum.GetValues<ShopProfile>(); profile.SelectedIndex=0;
        profile.SelectionChanged+=(_,_)=>modules.Text=DeveloperSetup.ProfileDescription((ShopProfile)profile.SelectedItem);
        commission.Click+=(_,_)=>Commission(); login.Click+=(_,_)=>Login();
        save.Click+=(_,_)=>Save(); logout.Click+=(_,_)=>LoginPage();
        listShops.Click+=(_,_)=>ListShops();newShop.Click+=(_,_)=>BusinessPage();
        saveModules.Click+=(_,_)=>SaveModules();shops.SelectionChanged+=(_,_)=>LoadModules();
        existingOwner.Checked+=(_,_)=>ownerName.IsEnabled=false;
        existingOwner.Unchecked+=(_,_)=>ownerName.IsEnabled=true;
        licencePage.Click+=(_,_)=>LicencePage();
        activateLicence.Click+=(_,_)=>LicenceAction(true);
        refreshLicence.Click+=(_,_)=>LicenceAction(false);
        LoginPage();
        if(test) Loaded+=(_,_)=>Dispatcher.BeginInvoke(new Action(TestFlow));
    }

    private void Page(string title)
    {
        body.Children.Clear(); status.Text="";
        body.Children.Add(new TextBlock { Text=title, FontSize=22, FontWeight=FontWeights.Bold });
        body.Children.Add(new TextBlock { Text="Development only — no live billing or customer activation.", Margin=new Thickness(0,4,0,12) });
    }

    private void Field(string name,Control control)
    {
        body.Children.Add(new TextBlock { Text=name, Margin=new Thickness(0,8,0,2) });
        control.Width=420; control.Height=30; control.HorizontalAlignment=HorizontalAlignment.Left; body.Children.Add(control);
    }

    private void ActionButton(Button button)
    {
        button.Margin=new Thickness(0,8,0,0); button.Padding=new Thickness(12,6,12,6);
        button.HorizontalAlignment=HorizontalAlignment.Left; body.Children.Add(button);
    }

    private void LoginPage()
    {
        signedIn=false; developer=""; password.Clear(); ownerPassword.Clear(); licenceKey.Clear();
        Page("Developer login");
        Field("Username",username); Field("Password",password);
        if(!File.Exists(path)) { Field("Developer display name",developerName); ActionButton(commission); }
        ActionButton(login); body.Children.Add(status);
    }

    private void Commission()
    {
        try
        {
            DeveloperSetup.Commission(path,username.Text,developerName.Text,password.Password);
            LoginPage(); status.Text="New test database initialized. Sign in.";
        }
        catch { status.Text="Initialization failed. Existing data was not replaced."; }
        finally { password.Clear(); }
    }

    private void Login()
    {
        try
        {
            if(!DeveloperSetup.VerifyDeveloper(path,username.Text,password.Password))
            { status.Text="Login denied. Check credentials or temporary lockout."; return; }
            developer=username.Text; signedIn=true; BusinessPage();
        }
        catch { status.Text="Login unavailable. Check database and input."; }
        finally { password.Clear(); }
    }

    private void BusinessPage()
    {
        Page("Stage a new business");
        business.Clear();type.Clear();owner.Clear();ownerName.Clear();ownerPassword.Clear();
        Field("Business name",business);Field("Business type",type);Field("Profile",profile);
        modules.Text=DeveloperSetup.ProfileDescription((ShopProfile)profile.SelectedItem);
        body.Children.Add(modules);
        existingOwner.IsChecked=false;body.Children.Add(existingOwner);
        Field("Owner username",owner);Field("Owner name",ownerName);
        Field("Owner password (12+ characters)",ownerPassword);Field("Confirm developer password",password);
        ActionButton(save);ActionButton(listShops);ActionButton(licencePage);ActionButton(logout);body.Children.Add(status);
    }

    private void Save()
    {
        if(!signedIn) return;
        try
        {
            long id=DeveloperSetup.StageBusiness(path,developer,password.Password,business.Text,type.Text,
                (ShopProfile)profile.SelectedItem,owner.Text,ownerName.Text,ownerPassword.Password,existingOwner.IsChecked==true);
            status.Text=$"Business {id} saved — setup incomplete; billing disabled.";
        }
        catch(UnauthorizedAccessException) { LoginPage();status.Text="Developer authentication failed."; }
        catch { status.Text="Setup failed. No partial business was saved."; }
        finally { password.Clear();ownerPassword.Clear(); }
    }

    private void ListShops()
    {
        if(!signedIn) return;
        try
        {
            var rows=DeveloperSetup.ListStagedBusinesses(path,developer,password.Password);
            Page("Existing staged businesses");
            Field("Business",shops); shops.ItemsSource=rows;shops.SelectedIndex=rows.Count>0?0:-1;
            body.Children.Add(new TextBlock { Text="Optional modules (Products, Units, POS always on)" });
            body.Children.Add(switches);LoadModules();
            Field("Owner username",owner);Field("Owner confirmation password",ownerPassword);
            Field("Confirm developer password",password);
            ActionButton(saveModules);ActionButton(newShop);ActionButton(licencePage);ActionButton(logout);body.Children.Add(status);
        }
        catch { status.Text="Business list unavailable. Confirm developer password."; }
        finally { password.Clear();ownerPassword.Clear(); }
    }

    private void LoadModules()
    {
        switches.Children.Clear();
        if(shops.SelectedItem is not StagedShop shop) return;
        foreach(ShopModules flag in Enum.GetValues<ShopModules>())
            if(flag!=ShopModules.None) switches.Children.Add(new CheckBox { Content=flag.ToString(),Tag=flag,IsChecked=shop.Modules.HasFlag(flag) });
    }

    private void SaveModules()
    {
        if(!signedIn || shops.SelectedItem is not StagedShop shop) return;
        try
        {
            ShopModules flags=ShopModules.None;
            foreach(CheckBox box in switches.Children) if(box.IsChecked==true) flags|=(ShopModules)box.Tag;
            DeveloperSetup.SaveStagedModules(path,developer,password.Password,shop.Id,shop.Revision,flags,owner.Text,ownerPassword.Password);
            var rows=DeveloperSetup.ListStagedBusinesses(path,developer,password.Password);
            shops.ItemsSource=rows;shops.SelectedItem=rows.First(x=>x.Id==shop.Id);
            LoadModules();status.Text="Modules saved.";
        }
        catch { status.Text="Module save denied. Check credentials, dependencies or refresh the business list."; }
        finally { password.Clear();ownerPassword.Clear(); }
    }

    private void LicencePage()
    {
        if (!signedIn) return;
        if (!ConfirmLicenceAccess()) return;
        Page("Software licence");
        ownerPassword.Clear();licenceKey.Clear();
        Field("Computer ID (read only)",computerId); computerId.Width=550;
        Field("Signed licence key",licenceKey); licenceKey.Width=550;licenceKey.Height=110;
        body.Children.Add(licenceStatus);
        Field("Confirm developer password",password);
        ActionButton(activateLicence);ActionButton(refreshLicence);
        ActionButton(newShop);ActionButton(logout);body.Children.Add(status);
        ShowLicence(licence.Check());
    }

    private bool ConfirmLicenceAccess()
    {
        try
        {
            if (signedIn && DeveloperSetup.VerifyDeveloper(path,developer,password.Password)) return true;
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
            username.Text="developer";developerName.Text="Test Developer";password.Password=secret;
            Click(commission);
            password.Password="wrong";Click(login);
            if(signedIn) throw new Exception("Wrong login accepted");
            password.Password=secret;Click(login);
            if(!signedIn) throw new Exception("Correct login denied");
            business.Text="Snack Shop";type.Text="Counter";owner.Text="owner";ownerName.Text="Owner";
            ownerPassword.Password=secret;profile.SelectedItem=ShopProfile.BillingOnly;password.Password=secret;
            Click(save);
            if(!status.Text.Contains("saved")) throw new Exception("Setup failed");
            using var db=LocalDatabase.Open(path);
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT COUNT(*) FROM Businesses WHERE SetupComplete=0 AND InventoryEnabled=0;";
            if(Convert.ToInt64(cmd.ExecuteScalar())!=1) throw new Exception("Staged business missing");
            password.Password=secret;Click(licencePage);
            if(!licenceStatus.Text.Contains("StateMissing")) throw new Exception("Missing licence state not shown");
            licenceKey.Text="invalid";password.Password="wrong";Click(activateLicence);
            if(!status.Text.Contains("authentication failed") || licenceKey.Text.Length!=0)
                throw new Exception("Licence reauthentication failed");
            licenceKey.Text="invalid";password.Password=secret;Click(activateLicence);
            if(!licenceStatus.Text.Contains("StateMissing") || !status.Text.Contains("billing remains disabled") ||
                licenceKey.Text.Length!=0 || password.Password.Length!=0 ||
                File.Exists(Path.Combine(Path.GetDirectoryName(path)!,"licence.state")))
                throw new Exception("Unprovisioned activation accepted");
            Click(logout);
            if(signedIn || password.Password.Length!=0) throw new Exception("Logout failed");
            ExitCode=0;
        }
        catch { ExitCode=1; }
        Close();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
