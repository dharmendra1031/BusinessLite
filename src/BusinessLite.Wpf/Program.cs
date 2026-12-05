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

internal sealed partial class SetupWindow : Window
{
    private readonly string path;
    private readonly StackPanel body=new() { Margin=new Thickness(20) };
    private readonly Grid shell=new();
    private readonly Grid contentHost=new();
    private readonly StackPanel footer=new() { Margin=new Thickness(18,6,18,8) };
    private readonly Border footerFrame=new() { Background=Brushes.White,Visibility=Visibility.Collapsed };
    private readonly StackPanel navigation=new() { Margin=new Thickness(16,24,16,16) };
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
    private readonly Button ownerEntry=new() { Content="Owner sign in" };
    private readonly Button ownerLogin=new() { Content="Sign in as owner" };
    private readonly Button ownerSelect=new() { Content="Open business preview" };
    private readonly Button ownerBack=new() { Content="Back to sign in" };
    private readonly ComboBox ownerBusinesses=new();
    private bool ownerMode;
    private OwnerPreviewSession? ownerSession;
    private readonly Button ownerSwitch=new() { Content="Switch business" };
    private OwnerBusinessPreview? preview;
    private bool signedIn;
    private string developer="";
    internal int ExitCode { get; private set; }

    internal SetupWindow(string path,bool test)
    {
        this.path=path;uiTest=test;
        licence=new OfflineLicense(Path.Combine(Path.GetDirectoryName(path)!,"licence.state"));
        Title="BusinessLite | WPF | Developer setup (development only)";
        Width=1140;Height=760;MinWidth=640;MinHeight=460;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new FontFamily("Segoe UI");FontSize=14;
        shell.Background=Canvas;
        shell.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(222)});
        shell.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        var side=new Border {Background=Navy,Child=navigation};
        shell.Children.Add(side);
        var scroll=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        contentHost.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
        contentHost.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        contentHost.Children.Add(scroll);footerFrame.Child=footer;Grid.SetRow(footerFrame,1);contentHost.Children.Add(footerFrame);
        Grid.SetColumn(contentHost,1);shell.Children.Add(contentHost);InstallBusyCard();
        body.SizeChanged+=(_,_)=>FitPage();
        ApplyStyle();
        profile.ItemsSource=Enum.GetValues<ShopProfile>(); profile.SelectedIndex=0;
        profile.SelectionChanged+=(_,_)=> { if(profile.SelectedItem is ShopProfile selected) modules.Text=DeveloperSetup.ProfileDescription(selected); };
        commission.Click+=(_,_)=>Commission(); login.Click+=(_,_)=>Login();
        save.Click+=(_,_)=>Save(); logout.Click+=(_,_)=>LoginPage();
        listShops.Click+=(_,_)=>ListShops();newShop.Click+=(_,_)=>BusinessPage();
        saveModules.Click+=(_,_)=>SaveModules();shops.SelectionChanged+=(_,_)=>LoadModules();
        existingOwner.Checked+=(_,_)=>ownerName.IsEnabled=false;
        existingOwner.Unchecked+=(_,_)=>ownerName.IsEnabled=true;
        licencePage.Click+=(_,_)=>LicencePage();
        activateLicence.Click+=(_,_)=>LicenceAction(true);
        refreshLicence.Click+=(_,_)=>LicenceAction(false);
        ownerEntry.Click+=(_,_)=>OwnerLoginPage();
        ownerBack.Click+=(_,_)=>LoginPage();
        ownerLogin.Click+=(_,_)=>OwnerSignIn();
        ownerSelect.Click+=(_,_)=>OpenOwnerBusiness();
        ownerSwitch.Click+=(_,_)=>ShowOwnerSelection();
        WireProducts();
        var sessionTimer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(5) };
        sessionTimer.Tick+=(_,_)=> { if(!actionBusy && ownerSession?.IsExpired==true) { LoginPage();status.Text="Owner access timed out. Sign in again."; } };
        Closing+=(_,e)=> { if(actionBusy) e.Cancel=true; };
        Closed+=(_,_)=> { sessionTimer.Stop();ownerSession?.Dispose(); };
        sessionTimer.Start();
        LoginPage();
        Loaded+=(_,_)=> { FitWorkArea();FitPage();username.Focus(); };
        if(test) Loaded+=(_,_)=>Dispatcher.BeginInvoke(new Action(TestFlow));
    }

    private static readonly Brush Navy=new SolidColorBrush(Color.FromRgb(19,39,68));
    private static readonly Brush Ink=new SolidColorBrush(Color.FromRgb(23,36,55));
    private static readonly Brush Muted=new SolidColorBrush(Color.FromRgb(71,85,105));
    private static readonly Brush Teal=new SolidColorBrush(Color.FromRgb(25,72,143));
    private static readonly Brush Canvas=new SolidColorBrush(Color.FromRgb(244,247,252));
    private static readonly Brush Line=new SolidColorBrush(Color.FromRgb(203,213,225));

    private FrameworkElement[] Reusable()=>[username,password,developerName,business,type,owner,ownerName,ownerPassword,
        profile,modules,commission,login,save,logout,existingOwner,listShops,shops,switches,saveModules,newShop,
        licencePage,computerId,licenceKey,licenceStatus,activateLicence,refreshLicence,status,ownerEntry,ownerLogin,ownerSelect,ownerBack,ownerBusinesses,ownerSwitch,productsNav,productSearch,productFind,productGrid,productAdd,productEdit,productName,productUnit,productPrice,productSku,productBarcode,productTrack,productSave,productCancel];

    private static string ProfileLabel(ShopProfile value) => value switch
    {
        ShopProfile.BillingOnly => "Billing only",
        ShopProfile.BillingCredit => "Billing + Udhar",
        ShopProfile.BillingPurchase => "Billing + Purchase",
        ShopProfile.BillingInventory => "Billing + Inventory",
        ShopProfile.FullRetail => "Full retail",
        _ => value.ToString()
    };

    private sealed class ProfileTextConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)
            => value is ShopProfile selected ? ProfileLabel(selected) : "";
        public object ConvertBack(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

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
        var template=new DataTemplate(typeof(ShopProfile));
        var itemLabel=new FrameworkElementFactory(typeof(TextBlock));
        itemLabel.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding {Converter=new ProfileTextConverter()});
        template.VisualTree=itemLabel;profile.ItemTemplate=template;
        foreach(var item in Reusable())
        {
            if(item is Control control) control.Foreground=Ink;
            if(item is TextBox text) { text.Padding=new Thickness(9,6,9,6);text.BorderBrush=Line;text.BorderThickness=new Thickness(1); }
            if(item is PasswordBox pass) { pass.Padding=new Thickness(9,6,9,6);pass.BorderBrush=Line;pass.BorderThickness=new Thickness(1); }
            if(item is Button button)
            {
                button.Background=Teal.Clone();button.Foreground=Brushes.White;button.BorderThickness=new Thickness(0);
                button.MinHeight=40;button.Padding=new Thickness(14,8,14,8);button.Margin=new Thickness(0,6,8,6);
                button.Cursor=System.Windows.Input.Cursors.Hand;
                button.MouseEnter+=(_,_)=>AnimateButton(button,true);button.MouseLeave+=(_,_)=>AnimateButton(button,false);
            }
        }
        status.Foreground=Ink;status.MaxWidth=650;status.Margin=new Thickness(0,12,0,0);
        modules.Foreground=Muted;modules.MaxWidth=294;licenceStatus.Foreground=Ink;
        commission.Content="Create test installation";login.Content="Sign in";save.Content="Create business";
        listShops.Content="Businesses & modules";logout.Content="Sign out";
    }

    private static TextBlock Copy(string text,double size=14,Brush? color=null,bool bold=false)
        => new() {Text=text,FontSize=size,Foreground=color??Ink,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap};

    private void NavButton(Button button,bool selected)
    {
        button.Background=selected?new SolidColorBrush(Color.FromRgb(32,81,154)):Navy.Clone();
        button.Foreground=Brushes.White;button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment=HorizontalAlignment.Left;button.Margin=new Thickness(0,3,0,3);
        navigation.Children.Add(button);
    }

    private void Page(string title)
    {
        ClearFieldError();
        ownerLogin.IsDefault=false;ownerSelect.IsDefault=false;productSave.IsDefault=false;productFind.IsDefault=false;
        ClearProductControls();
        foreach(var item in Reusable()) if(item.Parent is Panel parent) parent.Children.Remove(item);
        body.Children.Clear();navigation.Children.Clear();footer.Children.Clear();footerFrame.Visibility=Visibility.Collapsed;status.Text="";
        body.HorizontalAlignment=signedIn||preview is not null?HorizontalAlignment.Stretch:HorizontalAlignment.Center;
        body.MaxWidth=signedIn||preview is not null?double.PositiveInfinity:460;
        shell.ColumnDefinitions[0].Width=new GridLength(signedIn||preview is not null?222:310);
        navigation.Children.Add(Copy("BusinessLite",29,Brushes.White,true));
        var edition=Copy("WPF edition",14,new SolidColorBrush(Color.FromRgb(94,234,212)),true);
        edition.Name="FrameworkLabel";edition.Margin=new Thickness(0,2,0,8);navigation.Children.Add(edition);
        var subtitle=Copy(signedIn?"DEVELOPER WORKSPACE":ownerMode?"OWNER WORKSPACE":"OFFLINE RETAIL SOFTWARE",12,new SolidColorBrush(Color.FromRgb(203,213,225)),true);
        subtitle.Margin=new Thickness(0,5,0,24);navigation.Children.Add(subtitle);
        if(signedIn)
        {
            NavButton(newShop,title=="New business");NavButton(listShops,title=="Businesses & modules");
            NavButton(licencePage,title=="Software licence");NavButton(logout,false);
            var local=Copy("LOCAL INSTALLATION\nDevelopment build",12,new SolidColorBrush(Color.FromRgb(203,213,225)));
            local.Margin=new Thickness(0,26,0,0);navigation.Children.Add(local);
        }
        else if(ownerMode)
        {
            if(preview is not null)
            {
                var identity=new Border {Background=new SolidColorBrush(Color.FromRgb(28,52,85)),CornerRadius=new CornerRadius(8),
                    Padding=new Thickness(12),Margin=new Thickness(0,0,0,14),Child=Copy(preview.BusinessName+"\n"+preview.LocationName,14,Brushes.White,true)};
                navigation.Children.Add(identity);
                var masters=Copy("MASTERS",11,new SolidColorBrush(Color.FromRgb(203,213,225)),true);
                masters.Margin=new Thickness(8,6,0,5);navigation.Children.Add(masters);
                NavButton(productsNav,title is "Products" or "New product" or "Edit selling price");
                NavButton(ownerSwitch,false);
            }
            NavButton(ownerBack,false);
        }
        else
        {
            var intro=Copy("Your business.\nYour data.\nAlways local.",28,Brushes.White,true);
            intro.Margin=new Thickness(0,32,0,18);navigation.Children.Add(intro);
            navigation.Children.Add(Copy("Private, offline Windows workspace",14,new SolidColorBrush(Color.FromRgb(203,213,225))));
        }
        body.Children.Add(Copy(signedIn?"SETTINGS  /  "+title.ToUpperInvariant():preview is not null?"WORKSPACE  /  "+title.ToUpperInvariant():"SECURE LOCAL ACCESS",12,Muted,true));
        var heading=Copy(title,preview is not null?26:32,Ink,true);heading.Margin=new Thickness(0,7,0,6);body.Children.Add(heading);AnimateHeading(heading);
        var desc=Copy(signedIn?"Configure your installation and business settings.":ownerMode?(preview is not null?preview.BusinessName+"  /  "+preview.LocationName+"  •  Development":"Owner access • development preview only"):"Sign in with your installation-specific developer account.",14,Muted);
        desc.Margin=new Thickness(0,0,0,12);body.Children.Add(desc);
    }

    private StackPanel Card(Panel parent,string title,string detail,double width=330)
    {
        var stack=new StackPanel {Margin=new Thickness(14)};
        var border=new Border {Background=Brushes.White,BorderBrush=Line,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Width=FitWidth(width),Tag=width,Child=stack,Margin=new Thickness(0,0,12,12),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
        stack.Children.Add(Copy(title,18,Ink,true));
        var desc=Copy(detail,13,Muted);desc.Margin=new Thickness(0,4,0,7);stack.Children.Add(desc);
        parent.Children.Add(border);return stack;
    }

    private static void Field(StackPanel panel,string name,Control control,double width=292)
    {
        var label=Copy(name,13,Ink,true);label.Margin=new Thickness(0,5,0,4);panel.Children.Add(label);
        System.Windows.Automation.AutomationProperties.SetName(control,name);
        control.TabIndex=panel.Children.Count;
        control.Width=double.NaN;control.MaxWidth=width;control.Height=36;control.HorizontalAlignment=HorizontalAlignment.Stretch;
        control.Margin=new Thickness(0,0,0,4);panel.Children.Add(control);
    }

    private static void Primary(Panel panel,Button button)
    {
        button.Background=Teal.Clone();button.Foreground=Brushes.White;button.HorizontalAlignment=HorizontalAlignment.Left;
        button.HorizontalContentAlignment=HorizontalAlignment.Center;button.MinWidth=190;
        panel.Children.Add(button);
    }

    private void Actions(params Button[] buttons)
    {
        var row=new WrapPanel {Orientation=Orientation.Horizontal};
        foreach(var button in buttons)
        {
            button.Margin=new Thickness(0,2,8,2);
            Primary(row,button);
        }
        footer.Children.Add(row);status.Margin=new Thickness(0,4,0,0);
        footer.Children.Add(status);footerFrame.Visibility=Visibility.Visible;
        FitPage();
    }

    private void FitWorkArea()
    {
        var area=SystemParameters.WorkArea;
        MinWidth=Math.Min(640,area.Width);MinHeight=Math.Min(460,area.Height);
        Width=Math.Min(Width,area.Width);Height=Math.Min(Height,area.Height);
        Left=Math.Clamp(Left,area.Left,Math.Max(area.Left,area.Right-Width));
        Top=Math.Clamp(Top,area.Top,Math.Max(area.Top,area.Bottom-Height));
    }

    private double FitWidth(double preferred)
        => Math.Min(preferred,Math.Max(220,(body.ActualWidth>0?body.ActualWidth:680)-12));

    private void FitPage()
    {
        body.HorizontalAlignment=signedIn||preview is not null?HorizontalAlignment.Stretch:HorizontalAlignment.Center;
        body.MaxWidth=signedIn||preview is not null?double.PositiveInfinity:460;
        if(productGrid.Parent is not null) productGrid.Height=Math.Max(180,contentHost.ActualHeight-260);
        foreach(var element in body.Children)
        {
            if(element is Border card && card.Tag is double width) card.Width=FitWidth(width);
            if(element is WrapPanel row)
                foreach(var child in row.Children)
                    if(child is Border grouped && grouped.Tag is double preferred) grouped.Width=FitWidth(preferred);
        }
    }

    private Control? invalidField;
    private void ClearFieldError()
    {
        if(invalidField is not null)
        {
            invalidField.ClearValue(Control.BackgroundProperty);
            invalidField.BorderBrush=Line;
            invalidField=null;
        }
        status.Foreground=Ink;
    }

    private bool Invalid(Control field,string message)
    {
        ClearFieldError();
        invalidField=field;
        field.Background=new SolidColorBrush(Color.FromRgb(254,242,242));
        field.BorderBrush=new SolidColorBrush(Color.FromRgb(185,28,28));
        status.Foreground=new SolidColorBrush(Color.FromRgb(185,28,28));
        status.Text=message;
        field.BringIntoView();field.Focus();
        return false;
    }

    private bool ValidateLogin(bool fresh)
    {
        ClearFieldError();
        if(string.IsNullOrWhiteSpace(username.Text)) return Invalid(username,"Enter the developer username.");
        if(password.Password.Length==0) return Invalid(password,"Enter the developer password.");
        if(fresh && password.Password.Length<12) return Invalid(password,"Choose a developer password with at least 12 characters.");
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
        if(existingOwner.IsChecked!=true && string.IsNullOrWhiteSpace(ownerName.Text))
            return Invalid(ownerName,"Enter the owner display name.");
        if(ownerPassword.Password.Length==0) return Invalid(ownerPassword,"Enter the owner password.");
        if(existingOwner.IsChecked!=true && ownerPassword.Password.Length<12)
            return Invalid(ownerPassword,"Choose an owner password with at least 12 characters.");
        if(password.Password.Length==0) return Invalid(password,"Enter the developer password.");
        return true;
    }

    private static void OrderTabs(DependencyObject element,ref int index)
    {
        // Logical order follows the authored layout, not template visuals.
        if(element is Control control)
        {
            control.TabIndex=index++;
            return;
        }
        foreach(object child in LogicalTreeHelper.GetChildren(element))
            if(child is DependencyObject node) OrderTabs(node,ref index);
    }

    private void PrepareKeyboard(Control first)
    {
        int index=0;
        OrderTabs(body,ref index);
        OrderTabs(footer,ref index);
        OrderTabs(navigation,ref index);
        if(IsLoaded) first.Focus();
    }

    private static void AssertTab(Control from,Control to,bool forward)
    {
        from.Focus();
        var request=new System.Windows.Input.TraversalRequest(forward?
            System.Windows.Input.FocusNavigationDirection.Next:System.Windows.Input.FocusNavigationDirection.Previous);
        if(!from.MoveFocus(request) || !to.IsKeyboardFocused)
            throw new Exception("Native tab traversal failed: "+
                System.Windows.Automation.AutomationProperties.GetName(from)+" -> "+
                System.Windows.Automation.AutomationProperties.GetName(to));
    }

    private void LoginPage()
    {
        signedIn=false;developer="";ownerMode=false;ownerSession?.Dispose();ownerSession=null;preview=null;ownerBusinesses.ItemsSource=null;password.Clear();ownerPassword.Clear();licenceKey.Clear();
        bool fresh=!File.Exists(path);
        Page(fresh?"Set up your installation":"Welcome back");
        var card=Card(body,fresh?"First-time setup":"Developer sign in",
            fresh?"Create a new local test database. Existing databases are never replaced.":"Enter your developer credentials to manage this installation.",440);
        Field(card,"Username",username,400);Field(card,"Password",password,400);
        if(fresh) {Field(card,"Developer display name",developerName,400);Primary(card,commission);}
        else { Primary(card,login);Primary(card,ownerEntry); }
        commission.IsDefault=fresh;login.IsDefault=!fresh;save.IsDefault=false;saveModules.IsDefault=false;activateLicence.IsDefault=false;
        card.Children.Add(status);body.Children.Add(Copy("Development environment  •  No live billing",13,Muted));FitPage();
        PrepareKeyboard(username);
    }

    private void OwnerLoginPage()
    {
        if(signedIn || !File.Exists(path)) return;
        ownerMode=true;ownerSession?.Dispose();ownerSession=null;preview=null;ownerBusinesses.ItemsSource=null;
        username.Clear();password.Clear();ownerPassword.Clear();licenceKey.Clear();
        Page("Owner sign in");
        commission.IsDefault=false;login.IsDefault=false;save.IsDefault=false;saveModules.IsDefault=false;activateLicence.IsDefault=false;
        var card=Card(body,"Welcome to your shop","Sign in with your business owner account.",440);
        Field(card,"Owner username",username,400);Field(card,"Password",password,400);
        Primary(card,ownerLogin);card.Children.Add(status);
        ownerLogin.IsDefault=true;FitPage();PrepareKeyboard(username);
    }

    private void OwnerSignIn()
    {
        if(!ownerMode || signedIn || ownerSession is not null) return;
        ClearFieldError();
        if(string.IsNullOrWhiteSpace(username.Text)) { Invalid(username,"Enter the owner username.");return; }
        if(password.Password.Length==0) { Invalid(password,"Enter the owner password.");return; }
        try
        {
            ownerSession=OwnerAccess.SignIn(path,username.Text,password.Password);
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
            Page("Select your business");
            var card=Card(body,"Your businesses","Select an authorized shop and location. No password re-entry required.",440);
            ownerBusinesses.ItemsSource=rows;ownerBusinesses.SelectedIndex=0;
            Field(card,"Business and location",ownerBusinesses,400);
            Actions(ownerSelect);ownerSelect.IsDefault=true;PrepareKeyboard(ownerBusinesses);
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
            ownerBusinesses.ItemsSource=null;
            Page("Owner dashboard");
            var card=Card(body,selected.BusinessName,selected.BusinessType+" • "+selected.LocationName,440);
            card.Children.Add(Copy("Owner: "+selected.OwnerName,14,Ink,true));
            card.Children.Add(Copy("Business #"+selected.BusinessId+"  |  "+selected.Currency,13,Muted));
            card.Children.Add(Copy("Billing disabled — setup and licence acceptance required.",14,Ink,true));
            var enabled=Card(body,"Configured modules","Read-only configuration preview. No transactions available.",440);
            enabled.Children.Add(Copy("Products • Standard units available for staging; POS not yet available",13,Muted));
            foreach(ShopModules flag in Enum.GetValues<ShopModules>())
                if(flag!=ShopModules.None && selected.Modules.HasFlag(flag)) enabled.Children.Add(Copy(ModuleLabel(flag),14,Ink));
            FitPage();PrepareKeyboard(ownerBack);
        }
        catch { OwnerLoginPage();status.Text="Owner access denied or unavailable."; }
        finally { password.Clear(); }
    }

    private void Commission()
    {
        if(!ValidateLogin(true)) return;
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
        if(!ValidateLogin(false)) return;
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
        Page("New business");login.IsDefault=false;commission.IsDefault=false;save.IsDefault=true;
        saveModules.IsDefault=false;activateLicence.IsDefault=false;
        business.Clear();type.Clear();owner.Clear();ownerName.Clear();ownerPassword.Clear();password.Clear();licenceKey.Clear();
        var row=new WrapPanel {Orientation=Orientation.Horizontal};body.Children.Add(row);
        var details=Card(row,"01   Business details","Choose a profile for the shop.");
        Field(details,"Business name",business);Field(details,"Business type",type);Field(details,"Business profile",profile);
        modules.Text=DeveloperSetup.ProfileDescription((ShopProfile)profile.SelectedItem);
        details.Children.Add(Copy("Enabled by this profile",13,Ink,true));details.Children.Add(modules);
        var account=Card(row,"02   Owner account","Create an account or authorize an existing owner.");
        existingOwner.IsChecked=false;account.Children.Add(existingOwner);
        Field(account,"Owner username",owner);Field(account,"Owner display name",ownerName);
        Field(account,"Owner password (12+ characters)",ownerPassword);
        var confirmation=Card(body,"03   Confirm and save","Enter the developer password to save or open another protected page.",672);
        Field(confirmation,"Developer password",password);Actions(save);PrepareKeyboard(business);
    }

    private void Save()
    {
        if(!signedIn || !ValidateBusiness()) return;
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
        if(!RequirePasswordInput()) return;
        try
        {
            var rows=DeveloperSetup.ListStagedBusinesses(path,developer,password.Password);
            Page("Businesses & modules");save.IsDefault=false;activateLicence.IsDefault=false;saveModules.IsDefault=true;
            var row=new WrapPanel {Orientation=Orientation.Horizontal};body.Children.Add(row);
            var left=Card(row,"01   Select business","Only unused staged businesses are editable.");
            Field(left,"Business",shops);shops.ItemsSource=rows;shops.SelectedIndex=rows.Count>0?0:-1;
            left.Children.Add(Copy("Products, Units and POS are always enabled.",13,Muted));
            left.Children.Add(switches);LoadModules();
            var right=Card(row,"02   Confirm changes","Both developer and business owner approval are required.");
            Field(right,"Owner username",owner);Field(right,"Owner password",ownerPassword);
            Field(right,"Developer password",password);Actions(saveModules);PrepareKeyboard(shops);
        }
        catch { status.Text="Business list unavailable. Confirm developer password."; }
        finally { password.Clear();ownerPassword.Clear(); }
    }

    private void LoadModules()
    {
        switches.Children.Clear();
        if(shops.SelectedItem is not StagedShop shop) return;
        foreach(ShopModules flag in Enum.GetValues<ShopModules>())
            if(flag!=ShopModules.None) switches.Children.Add(new CheckBox { Content=ModuleLabel(flag),Tag=flag,IsChecked=shop.Modules.HasFlag(flag),Margin=new Thickness(0,3,0,3),Foreground=Ink });
        int index=0;OrderTabs(body,ref index);OrderTabs(footer,ref index);OrderTabs(navigation,ref index);
    }

    private void SaveModules()
    {
        if(!signedIn) return;
        ClearFieldError();
        if(shops.SelectedItem is not StagedShop shop) { Invalid(shops,"Select a staged business.");return; }
        if(string.IsNullOrWhiteSpace(owner.Text)) { Invalid(owner,"Enter the owner username.");return; }
        if(ownerPassword.Password.Length==0) { Invalid(ownerPassword,"Enter the owner password.");return; }
        if(password.Password.Length==0) { Invalid(password,"Enter the developer password.");return; }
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
        if (!RequirePasswordInput() || !ConfirmLicenceAccess()) return;
        Page("Software licence");save.IsDefault=false;saveModules.IsDefault=false;activateLicence.IsDefault=true;
        ownerPassword.Clear();licenceKey.Clear();
        var deviceCard=Card(body,"01   Device & validity","The licence is bound to this Windows device. No online activation.",640);
        Field(deviceCard,"Computer ID (read only)",computerId,600);deviceCard.Children.Add(licenceStatus);
        var activationCard=Card(body,"02   Activate or renew","Paste the signed licence from the authorised issuer. Expiry cannot be edited.",640);
        Field(activationCard,"Signed licence key",licenceKey,600);licenceKey.Height=78;
        Field(activationCard,"Developer password",password);
        Actions(activateLicence,refreshLicence);
        ShowLicence(licence.Check());FitPage();PrepareKeyboard(licenceKey);
    }

    private bool RequirePasswordInput()
    {
        if(password.Password.Length>0) return true;
        return Invalid(password,"Enter the developer password on this page to continue.");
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
        ClearFieldError();
        if(password.Password.Length==0) { Invalid(password,"Enter the developer password.");return; }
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

    private void Capture(string name)
    {
        CaptureAtCurrentSize(name);
        if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE"))) return;
        double originalWidth=Width,originalHeight=Height;
        try
        {
            Width=800;Height=600;UpdateLayout();FitPage();CaptureAtCurrentSize(name+"-compact");
            Width=680;Height=500;UpdateLayout();FitPage();CaptureAtCurrentSize(name+"-narrow");
        }
        finally {Width=originalWidth;Height=originalHeight;UpdateLayout();FitPage();}
    }

    private void CaptureAtCurrentSize(string name)
    {
        string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if(string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);UpdateLayout();
        var dpi=VisualTreeHelper.GetDpi(shell);
        File.AppendAllText(Path.Combine(output,"display-metrics.txt"),$"{name}; dpi={dpi.PixelsPerInchX:0}x{dpi.PixelsPerInchY:0}; windowDIP={ActualWidth:0}x{ActualHeight:0}; clientDIP={shell.ActualWidth:0}x{shell.ActualHeight:0}; workAreaDIP={SystemParameters.WorkArea.Width:0}x{SystemParameters.WorkArea.Height:0}\n");
        if(!Title.Contains("WPF") || !navigation.Children.OfType<TextBlock>().Any(label=>
            label.Name=="FrameworkLabel" && label.Text=="WPF edition" && label.IsVisible))
            throw new Exception("WPF identity label missing: "+name);
        if(signedIn || name.StartsWith("09-") || name.StartsWith("10-") || name.StartsWith("11-"))
        {
            Button[] required=name.StartsWith("09-") ? [productAdd,productEdit] :
                name.StartsWith("10-") || name.StartsWith("11-") ? [productSave,productCancel] :
                new[] {save,saveModules,activateLicence,refreshLicence}.Where(b=>b.IsVisible).ToArray();
            if(!footerFrame.IsVisible || required.Length==0 || status.Parent!=footer)
                throw new Exception("Persistent action area missing: "+name);
            var viewport=new Rect(0,0,shell.ActualWidth,shell.ActualHeight);
            var footerBounds=footerFrame.TransformToAncestor(shell).TransformBounds(new Rect(0,0,footerFrame.ActualWidth,footerFrame.ActualHeight));
            foreach(var button in required)
            {
                var bounds=button.TransformToAncestor(shell).TransformBounds(new Rect(0,0,button.ActualWidth,button.ActualHeight));
                if(!viewport.Contains(bounds) || !footerBounds.Contains(bounds) || bounds.Width<=0 || bounds.Height<=0)
                    throw new Exception("Action outside visible footer: "+name+" "+button.Content);
            }
        }
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(shell.ActualWidth*dpi.DpiScaleX),(int)Math.Ceiling(shell.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        bitmap.Render(shell);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file=File.Create(Path.Combine(output,name+".png"));encoder.Save(file);
    }

    private async void TestFlow()
    {
        try
        {
            string secret="Test-"+Guid.NewGuid().ToString("N");
            username.Text="developer";developerName.Text="Test Developer";password.Password=secret;
            password.Clear();Capture("01-initial-setup");password.Password=secret;
            Click(commission);Capture("02-login");
            AssertTab(username,password,true);AssertTab(password,username,false);
            if(!login.IsDefault || commission.IsDefault) throw new Exception("Login default action missing");
            username.Clear();password.Password="wrong";Click(login);
            if(signedIn || invalidField!=username || !status.Text.Contains("username")) throw new Exception("Required login field not highlighted");
            username.Text="developer";password.Password="wrong";Click(login);
            if(signedIn) throw new Exception("Wrong login accepted");
            password.Password=secret;Click(login);
            if(!signedIn) throw new Exception("Correct login denied");
            AssertTab(business,type,true);AssertTab(type,business,false);
            if(!save.IsDefault || login.IsDefault) throw new Exception("Business default action missing");
            Click(save);
            if(invalidField!=business || !status.Text.Contains("business name")) throw new Exception("Required business field not highlighted");
            business.Text="Snack Shop";Click(save);
            if(invalidField!=type || business.Text!="Snack Shop") throw new Exception("Validation lost input");
            ClearFieldError();status.Text="";
            business.Text="Snack Shop";Capture("03-business-setup");
            if(business.Text!="Snack Shop") throw new Exception("Resize lost business input");
            business.Text="Snack Shop";type.Text="Counter";owner.Text="owner";ownerName.Text="Owner";
            ownerPassword.Password=secret;profile.SelectedItem=ShopProfile.BillingOnly;password.Password=secret;
            double normalWidth=Width,normalHeight=Height;
            Width=800;Height=600;UpdateLayout();FitPage();
            Click(save);
            Width=normalWidth;Height=normalHeight;UpdateLayout();FitPage();
            if(!status.Text.Contains("saved")) throw new Exception("Setup failed");
            using var db=LocalDatabase.Open(path);
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT COUNT(*) FROM Businesses WHERE SetupComplete=0 AND InventoryEnabled=0;";
            if(Convert.ToInt64(cmd.ExecuteScalar())!=1) throw new Exception("Staged business missing");
            Click(listShops);
            if(!status.Text.Contains("Enter the developer password")) throw new Exception("Navigation prompt missing");
            password.Password=secret;Click(listShops);
            if(shops.SelectedItem is not StagedShop) throw new Exception("Business navigation failed");
            if(!saveModules.IsDefault || save.IsDefault) throw new Exception("Module default action missing");
            var discount=switches.Children.OfType<CheckBox>().Single(box=>box.Tag is ShopModules flag && flag==ShopModules.Discount);
            discount.IsChecked=true;owner.Text="owner";ownerPassword.Password=secret;password.Password=secret;Click(saveModules);
            if(!status.Text.Contains("Modules saved") || shops.SelectedItem is not StagedShop changed || !changed.Modules.HasFlag(ShopModules.Discount))
                throw new Exception("Module UI persistence failed");
            Capture("04-modules");
            password.Password=secret;Click(licencePage);Capture("05-licence");
            if(!licenceStatus.Text.Contains("StateMissing")) throw new Exception("Missing licence state not shown");
            if(!activateLicence.IsDefault || saveModules.IsDefault) throw new Exception("Licence default action missing");
            AssertTab(licenceKey,password,true);AssertTab(password,licenceKey,false);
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
            DeveloperSetup.StageBusiness(path,"developer",secret,"Other shop","Retail",ShopProfile.FullRetail,"other","Other",secret);
            DeveloperSetup.StageBusiness(path,"developer",secret,"Tea Shop","Counter",ShopProfile.BillingOnly,"owner","",secret,true);
            Click(ownerEntry);Capture("06-owner-login");
            username.Text="developer";password.Password=secret;Click(ownerLogin);
            if(!ownerMode || ownerSession is not null || !status.Text.Contains("denied")) throw new Exception("Developer entered owner mode");
            username.Text="owner";password.Password=secret;Click(ownerLogin);
            if(!ownerMode || signedIn || ownerBusinesses.Items.Count!=2 || password.Password.Length!=0) throw new Exception("Owner selection isolation failed");
            Capture("07-owner-selection");
            Click(ownerSelect);
            if(preview is null || preview.BusinessName!="Snack Shop" || signedIn || password.Password.Length!=0 ||
                navigation.Children.Contains(newShop)) throw new Exception("Owner preview failed");
            Capture("08-owner-dashboard");
            Click(productsNav);
            if(productGrid.Items.Count!=0) throw new Exception("Unexpected initial products");
            Click(productAdd);
            if(productName.Parent is null || productPrice.Parent is null || productName.Parent==productPrice.Parent ||
                !navigation.Children.OfType<Border>().Any(border=>border.Child is TextBlock label && label.Text.Contains("Snack Shop")))
                throw new Exception("Business SaaS-inspired product layout missing.");
            if(productTrack.Parent is not null) throw new Exception("Inventory OFF shows tracking");
            Click(productSave);await pendingProductAction;
            if(invalidField!=productName) throw new Exception("Product name validation missing");
            productName.Text="Samosa";productPrice.Text="10";productSku.Text="SN-1";productBarcode.Text="4006381333932";
            Click(productSave);await pendingProductAction;
            if(invalidField!=productBarcode) throw new Exception("Invalid barcode not highlighted");
            productBarcode.Text="4006381333931";
            Capture("10-product-create");
            Click(productSave);await pendingProductAction;
            if(productGrid.Items.Count!=1) throw new Exception("Product create UI failed");
            Capture("09-products");
            if(lastOutcome!="success" || actionBusy || !shell.IsEnabled) throw new Exception("Success feedback or action restoration missing");
            Click(productAdd);productName.Text="Duplicate";productPrice.Text="11";productSku.Text="SN-1";
            Click(productSave);await pendingProductAction;
            if(lastOutcome!="failure" || productName.Text!="Duplicate" || actionBusy || !productSave.IsEnabled)
                throw new Exception("Failure popup or input retention missing");
            Click(productCancel);
            if(productGrid.Items.Count!=1) throw new Exception("Duplicate product was committed");
            productSearch.Text="missing";Click(productFind);await pendingProductAction;
            if(productGrid.Items.Count!=0) throw new Exception("Product search failed");
            productSearch.Text="SN-1";Click(productFind);await pendingProductAction;
            if(productGrid.Items.Count!=1) throw new Exception("Product SKU search failed");
            productSearch.Text="04006381333931";Click(productFind);await pendingProductAction;
            if(productGrid.Items.Count!=1) throw new Exception("Equivalent barcode UI search failed");
            productGrid.SelectedIndex=0;Click(productEdit);
            productPrice.Text="12.50";Capture("11-product-price");
            Click(productSave);await pendingProductAction;
            if(productGrid.Items.Count!=1 || productGrid.Items[0] is not ProductDisplay changedProduct || changedProduct.Source.SellingPricePaise!=1250)
                throw new Exception("Product price UI failed");
            Click(ownerSwitch);
            if(ownerBusinesses.Items.Count!=2 || password.Password.Length!=0) throw new Exception("Business switch list failed");
            ownerBusinesses.SelectedIndex=1;
            Click(ownerSelect);
            if(preview?.BusinessName!="Tea Shop" || password.Password.Length!=0) throw new Exception("Passwordless authorized switch failed");
            Click(productsNav);
            if(productGrid.Items.Count!=0) throw new Exception("Other business catalogue leaked");
            var former=ownerSession;
            Click(ownerBack);
            if(ownerMode || preview is not null || ownerSession is not null || ownerBusinesses.Items.Count!=0) throw new Exception("Owner logout failed");
            if(former is null || !former.IsExpired) throw new Exception("Owner session not invalidated");
            ExitCode=0;
        }
        catch(Exception ex)
        {
            string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
            if(!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                File.AppendAllText(Path.Combine(output,"diagnostics.txt"),ex.GetType().Name+"\n"+ex.Message+"\n"+ex.StackTrace+"\n");
            }
            ExitCode=1;
        }
        Close();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
