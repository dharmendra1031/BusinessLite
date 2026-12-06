using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BusinessLite.Core.Setup;
using BusinessLite.Licensing;
using BusinessLite.Core.Database;

namespace BusinessLite.Wpf;

internal sealed partial class SetupWindow : Window
{
    private readonly LoginView loginView = new();
    private readonly BusinessSetupView businessSetupView = new();
    private readonly LicenceView licenceView = new();
    private readonly string path;
    private readonly StackPanel body=new() { Margin=new Thickness(20) };
    private readonly Grid shell=new();
    private readonly Grid contentHost=new();
    private readonly StackPanel footer=new() { Margin=new Thickness(18,6,18,8) };
    private readonly Border footerFrame=new() { Background=Brushes.White,Visibility=Visibility.Collapsed };
    private readonly StackPanel navigation=new() { Margin=new Thickness(16,24,16,16) };
    private readonly TextBlock status=new() { TextWrapping=TextWrapping.Wrap };
    private TextBox username => loginView.Username;
    private PasswordBox password => loginView.Password;
    private TextBox developerName => loginView.DeveloperName;
    private TextBox business => businessSetupView.BusinessName;
    private TextBox type => businessSetupView.BusinessType;
    private TextBox owner => businessSetupView.OwnerUsername;
    private TextBox ownerName => businessSetupView.OwnerName;
    private PasswordBox ownerPassword => businessSetupView.OwnerPassword;
    private ComboBox profile => businessSetupView.Profile;
    private TextBlock modules => businessSetupView.Modules;
    private Button commission => loginView.Commission;
    private Button login => loginView.Login;
    private Button save => businessSetupView.Save;
    private readonly Button logout=new() { Content="Logout" };
    private CheckBox existingOwner => businessSetupView.ExistingOwner;
    private Button listShops => businessSetupView.ListShops;
    private ComboBox shops => businessSetupView.Shops;
    private StackPanel switches => businessSetupView.Switches;
    private Button saveModules => businessSetupView.SaveModules;
    private Button newShop => businessSetupView.NewShop;
    private readonly OfflineLicense licence;
    private Button licencePage => licenceView.LicencePage;
    private TextBox computerId => licenceView.ComputerId;
    private TextBox licenceKey => licenceView.LicenceKey;
    private TextBlock licenceStatus => licenceView.LicenceStatus;
    private Button activateLicence => licenceView.ActivateLicence;
    private Button refreshLicence => licenceView.RefreshLicence;
    private Button ownerEntry => loginView.OwnerEntry;
    private Button ownerLogin => loginView.OwnerLogin;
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
        return loginView.Validate(fresh, Invalid);
    }

    private bool ValidateBusiness()
    {
        ClearFieldError();
        return businessSetupView.Validate(password, Invalid);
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

    private void ShowLicence(LicenceStatus result) => licenceView.Show(licence, result);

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
}
