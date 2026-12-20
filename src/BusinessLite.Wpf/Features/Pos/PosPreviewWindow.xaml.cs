using BusinessLite.Core.Parties;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class PosPreviewWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private readonly PosPreviewCart cart = new();
    private readonly ObservableCollection<PosLineDisplay> cartRows = [];
    private bool busy;
    private bool paymentOpen;
    private bool customerReading;
    private Action? paymentCustomerUpdate;
    private Button? paymentPreset;
    private bool cashTenderIsSuggested;
    private readonly Queue<string> scanQueue = new();
    private readonly List<string> scanIssues = new();
    private int scanIssueCount;
    private bool scanning;
    private readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private bool searchReading;
    private bool closed;
    private long searchVersion;
    private string? resultsTerm;
    private PosProductDisplay[] resultRows = [];
    private bool cardsVisible;
    private int cardPage, categoryPage;
    private long? currentCategory, parentCategory;
    private bool moreProducts, moreCategories, bindingHierarchy;
    private IReadOnlyList<PosCategoryChoice> hierarchy = [];
    private string? currentBrand;
    private bool popular = true, favouritesOnly;
    private readonly PosFavouriteStore favourites;
    private IReadOnlyList<string> brands = [];
    private const int CardPageSize = 24;
    private const int CategoryPageSize = 6;
    private readonly Queue<PrintJob> printQueue = new();
    private bool printing;
    private InvoiceHistoryWindow.PrintChoice? printChoice;

    private sealed record PrintJob(InvoiceSnapshot Invoice, InvoiceHistoryWindow.PrintChoice Choice);
    private bool Operational => scope.InstallationSetupComplete && scope.BusinessSetupComplete;
    internal bool AccessDenied { get; private set; }

    internal PosPreviewWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        this.workspace = workspace;
        this.scope = scope;
        favourites = new PosFavouriteStore(workspace.DatabasePath, scope.BusinessId, scope.LocationId);
        InitializeComponent();
        basket.ItemsSource = cartRows;
        search.TextChanged += (_, _) => ScheduleSearch();
        searchTimer.Tick += SearchTimerTick;
        Closed += (_, _) => { closed = true; searchTimer.Stop(); };
        identity.Text = scope.BusinessName + "  /  " + scope.LocationName + "  •  " + scope.Currency;
        customerPanel.Visibility = scope.Modules.HasFlag(ShopModules.Customer) ? Visibility.Visible : Visibility.Collapsed;
        creditPanel.Visibility = fullCreditButton.Visibility = scope.Modules.HasFlag(ShopModules.CustomerCredit) ? Visibility.Visible : Visibility.Collapsed;
        if (Operational)
        {
            Title = "BusinessLite — POS billing";
            billingMode.Text = "Sales counter";
            paymentButton.Content = "Payment (F8)";
            invoiceHistory.Visibility = autoPrint.Visibility = Visibility.Visible;
        }
        ApplyShopLanguage();
        ShowCatalogueView(ShopUi.PosCards);
        UpdateCustomerHeader();
        Loaded += async (_, _) =>
        {
            RefreshCart();
            if (Operational) await ResolveOnOpenAsync();
            if (!AccessDenied) await SearchAsync();
            search.Focus();
        };
        cash.TextChanged += (_, _) => { creditConfirmed.IsChecked = false; settlement.Text = ""; };
        customerChoice.SelectionChanged += (_, _) =>
        {
            creditConfirmed.IsChecked = false;
            settlement.Text = "";
            UpdateCustomerHeader();
            paymentCustomerUpdate?.Invoke();
        };
        creditDue.SelectedDateChanged += (_, _) => { creditConfirmed.IsChecked = false; settlement.Text = ""; };
        creditConfirmed.Checked += (_, _) => settlement.Text = "";
        creditConfirmed.Unchecked += (_, _) => settlement.Text = "";
        upi.TextChanged += (_, _) => { upiConfirmed.IsChecked = false; creditConfirmed.IsChecked = false; settlement.Text = ""; };
        tender.TextChanged += (_, _) => { cashTenderIsSuggested = false; settlement.Text = ""; };
        upiConfirmed.Checked += (_, _) => settlement.Text = "";
        upiConfirmed.Unchecked += (_, _) => settlement.Text = "";
        Closing += (_, e) =>
        {
            if (busy) { e.Cancel = true; return; }
            if (printing) { e.Cancel = true; printStatus.Text = "Print work still pending. Billing is available; close after submission finishes."; return; }
            if (!AccessDenied && cart.Lines.Count > 0 && !ActionFeedback.Confirm(this,
                "Discard the current cart? A pending checkout, if any, remains recoverable.", "Exit billing")) e.Cancel = true;
        };
    }

    private void ApplyShopLanguage()
    {
        var template = (DataTemplate)FindResource("ShopActionTemplate");
        paymentMethodTitle.Text = ShopUi.Text("Payment method", "पैसे कैसे मिले?");
        cashAppliedLabel.Text = ShopUi.Text("Cash applied", "बिल में नकद");
        upiAppliedLabel.Text = ShopUi.Text("UPI applied", "बिल में UPI");
        tenderLabel.Text = ShopUi.Text("Cash received from customer", "ग्राहक ने कितने नकद पैसे दिए?");
        dueLabel.Text = ShopUi.Text("Credit due date", "पैसे कब मिलेंगे?");
        productsTitle.Text = ShopUi.Text("Products", "सामान");
        catalogueFilters.Header = ShopUi.Text("Filters and categories", "फ़िल्टर और श्रेणियाँ");
        groupCaption.Text = ShopUi.Text("Group", "मुख्य वर्ग");
        subGroupCaption.Text = ShopUi.Text("Sub group", "उपवर्ग");
        categoryCaption.Text = ShopUi.Text("Category", "श्रेणी");
        brandCaption.Text = ShopUi.Text("Brand", "ब्रांड");
        favouriteItems.Content = ShopUi.Text("★ Favourites", "★ पसंदीदा");
        popularItems.Content = ShopUi.Text("Fast selling", "रोज बिकने वाले");
        popularItems.ToolTip = ShopUi.Text("Most bills in the last 30 days; other items follow", "पिछले 30 दिनों में सबसे अधिक बिलों में बिके सामान पहले");
        allCategories.Content = ShopUi.Text("All", "सभी");
        upCategory.Content = ShopUi.Text("Back", "पीछे");
        uncategorized.Content = ShopUi.Text("Other items", "बिना वर्ग");
        System.Windows.Automation.AutomationProperties.SetName(previousCategories, ShopUi.Text("Previous categories", "पिछले वर्ग"));
        System.Windows.Automation.AutomationProperties.SetName(nextCategories, ShopUi.Text("Next categories", "अगले वर्ग"));
        searchHint.Text = ShopUi.Text("Scan or search • Down: list • Enter on product: quantity • F8: payment",
            "बारकोड स्कैन करें या सामान चुनें। सूची में Enter से मात्रा चुनें।");
        billTitle.Text = ShopUi.Text("Current bill", "अभी का बिल");
        totalLabel.Text = ShopUi.Text("Bill total", "बिल कुल");
        totalLabel.ToolTip = ShopUi.Text("Final payable is shown at payment, including applicable cash round-off.",
            "अंतिम रकम और लागू नकद राउंड ऑफ भुगतान के समय दिखते हैं।");
        ShopUi.Action(exitButton, "Exit (Esc)", "बाहर (Esc)", "\uE8BB", template);
        ShopUi.Action(findProductButton, "Find / scan (Enter)", "खोजें / स्कैन करें", "\uE721", template);
        ShopUi.Action(clearBillButton, "Clear cart", "बिल खाली करें", "\uE74D", template);
        ShopUi.Action(clearCustomerButton, "Clear", "हटाएं", "\uE711", template);
        ShopUi.Action(findCustomerButton, "Find", "ग्राहक खोजें", "\uE721", template);
        ShopUi.Action(invoiceHistory, "Old bills", "पुराने बिल", "\uE8A5", template);
        autoPrint.Content = ShopUi.Text("Auto-print", "अपने आप प्रिंट");
        autoPrint.ToolTip = ShopUi.Text("Configure printer in Old bills.", "पुराने बिल में प्रिंटर चुनें।");
        ShopUi.Action(cashMode, "Cash", "नकद", "\uE8C7", template, 52);
        ShopUi.Action(upiMode, "UPI", "UPI", "\uE8C8", template, 52);
        ShopUi.Action(mixedMode, "Mixed / partial", "कुछ नकद / UPI", "\uE8AB", template, 52);
        ShopUi.Action(fullCreditButton, "Udhar", "उधार", "\uE82D", template, 52);
        ShopUi.Action(paymentButton, Operational ? "Take payment (F8)" : "Payment preview (F8)",
            Operational ? "पैसे लें (F8)" : "पैसे लेने का अभ्यास", "\uE8C7", template, 60);
        ShopUi.Action(listViewButton, "List", "सूची", "\uE8FD", template, 38);
        ShopUi.Action(cardViewButton, "Cards", "कार्ड", "\uECA5", template, 38);
        ShopUi.Action(previousCards, "Previous", "पीछे", "\uE76B", template, 38);
        ShopUi.Action(nextCards, "Next", "आगे", "\uE76C", template, 38);
        ShopUi.Action(exactCashButton, "Exact amount", "पूरे पैसे", "\uE73E", template);
        upiConfirmed.Content = ShopUi.Text("UPI received and confirmed", "UPI में पैसे आ गए हैं");
        creditConfirmed.Content = ShopUi.Text("Confirm remaining Udhar", "बाकी पैसे उधार रखें");
        if (ShopUi.Hindi)
        {
            Title = Operational ? "BusinessLite — नया बिल" : "BusinessLite — बिल का अभ्यास";
            billingMode.Text = Operational ? "बिक्री काउंटर" : "अभ्यास — असली बिल नहीं बनेगा";
            products.Columns[0].Header = "सामान";
            products.Columns[1].Header = "इकाई";
            products.Columns[2].Header = "भाव";
            basket.Columns[0].Header = "सामान";
            basket.Columns[1].Header = "मात्रा";
            basket.Columns[2].Header = "भाव";
            basket.Columns[3].Header = "रकम";
        }
    }

    private void ExactCashClick(object sender, RoutedEventArgs e)
    {
        if (paymentOpen && paymentPreset == cashMode)
        {
            tender.Text = cash.Text;
            cashTenderIsSuggested = true;
        }
    }

    private void CashNoteClick(object sender, RoutedEventArgs e)
    {
        if (!paymentOpen || paymentPreset != cashMode || scope.Currency != "INR" ||
            sender is not Button { Tag: string note }) return;
        try
        {
            const long max = QuantityConversion.MaximumLinePaise;
            long notePaise = QuantityConversion.ParseScaled(note, 100, max);
            long received = cashTenderIsSuggested || string.IsNullOrWhiteSpace(tender.Text)
                ? 0 : QuantityConversion.ParseScaled(tender.Text, 100, max);
            if (received > max - notePaise) throw new ArgumentException();
            tender.Text = ProductApplicationService.FormatPrice(received + notePaise);
            cashTenderIsSuggested = false;
        }
        catch (ArgumentException)
        {
            paymentValidation.Text = ShopUi.Text("Check the cash received before adding another note.",
                "अगला नोट जोड़ने से पहले मिली नकद रकम जांचें।");
            paymentValidation.Visibility = Visibility.Visible;
        }
    }

    private bool Ready => !busy && !AccessDenied && workspace.HasProductScope &&
        workspace.SelectedBusiness == scope;

    private bool Accepted<T>(ProductOperationResult<T> result)
    {
        if (result.Succeeded) return true;
        AccessDenied = result.Error == ProductOperationError.AccessDenied;
        status.Text = result.Message ?? "Operation unavailable.";
        return false;
    }

    private void ScheduleSearch()
    {
        searchVersion++;
        cardPage = 0;
        searchTimer.Stop();
        string term = search.Text.Trim();
        // Numeric scanner input uses the exact lookup on Enter, not type-ahead.
        // Clearing a text query returns to the current category.
        if (!closed && (term.Length == 0 || !term.All(char.IsDigit)))
            searchTimer.Start();
    }

    private async void SearchTimerTick(object? sender, EventArgs e)
    {
        searchTimer.Stop();
        if (closed || AccessDenied) return;
        if (!Ready || searchReading)
        {
            searchTimer.Start();
            return;
        }
        await SearchAsync();
    }

    private async Task SearchAsync()
    {
        if (closed || !Ready) return;
        searchTimer.Stop();
        if (searchReading) { searchTimer.Start(); return; }
        string term = search.Text;
        long version = searchVersion;
        searchReading = true;
        categorySelectors.IsEnabled = false;
        try
        {
            var result = await workspace.ReadPosCatalogueAsync(scope, currentCategory, term,
                checked(categoryPage * CategoryPageSize), checked(cardPage * CardPageSize), currentBrand, popular,
                favouritesOnly ? favourites.Snapshot() : null);
            // Never replace a newer query, selected product or a busy checkout.
            if (closed || version != searchVersion || !Ready || search.Text != term) return;
            if (!Accepted(result) || result.Value is not { } page) return;
            parentCategory = page.ParentId;
            hierarchy = page.Hierarchy;
            brands = page.Brands;
            BindHierarchy();
            moreProducts = page.MoreProducts;
            moreCategories = page.MoreCategories;
            categoryTiles.ItemsSource = page.Categories.Select(c => new PosCategoryDisplay(c.Id, c.Name, DecodePhoto(c.Photo))).ToArray();
            categoryPath.Text = !string.IsNullOrWhiteSpace(term) ? ShopUi.Text("Search all items", "सभी सामान में खोज") :
                currentCategory == 0 ? ShopUi.Text("Other items", "बिना वर्ग") :
                favouritesOnly ? ShopUi.Text("Favourites", "पसंदीदा सामान") :
                currentCategory is null ? (popular && currentBrand is null ? ShopUi.Text("Fast selling first", "रोज बिकने वाले पहले") :
                    ShopUi.Text("All items", "सभी सामान")) : page.Path;
            upCategory.IsEnabled = currentCategory.HasValue;
            previousCategories.IsEnabled = categoryPage > 0;
            nextCategories.IsEnabled = moreCategories;
            categoryStrip.Visibility = page.Categories.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            previousCategories.Visibility = categoryPage > 0 ? Visibility.Visible : Visibility.Collapsed;
            nextCategories.Visibility = moreCategories ? Visibility.Visible : Visibility.Collapsed;
            resultRows = page.Items.Select(p => new PosProductDisplay(p.Product, CurrencyLabel, DecodePhoto(p.Photo), favourites.Contains(p.Product.Id))).ToArray();
            products.ItemsSource = resultRows;
            RefreshCardPage();
            resultsTerm = term;
            status.Text = resultRows.Length == 0 ? (favouritesOnly && string.IsNullOrWhiteSpace(term)
                ? ShopUi.Text("No favourites yet. Open All and click a product star.", "अभी पसंदीदा सामान नहीं हैं। सभी खोलकर सामान का तारा दबाएं।")
                : ShopUi.Text("No matching items.", "कोई सामान नहीं मिला।")) :
                resultRows.Length + ShopUi.Text(" items on this page.", " सामान इस पेज पर।");
        }
        finally
        {
            searchReading = false;
            categorySelectors.IsEnabled = !AccessDenied && !closed;
            if (AccessDenied && !closed) Close();
        }
    }

    private string CurrencyLabel => scope.Currency == "INR" ? "₹" : scope.Currency + " ";
    private string Money(long amount) => CurrencyLabel + ProductApplicationService.FormatPrice(amount);

    private void ShowCatalogueView(bool cards)
    {
        cardsVisible = cards;
        products.Visibility = cards ? Visibility.Collapsed : Visibility.Visible;
        cardPanel.Visibility = cards ? Visibility.Visible : Visibility.Collapsed;
        if (cards) RefreshCardPage();
        else productCards.ItemsSource = null;
        listViewButton.Style = (Style)FindResource(cards ? "CommonButton" : "CommonPrimaryButton");
        cardViewButton.Style = (Style)FindResource(cards ? "CommonPrimaryButton" : "CommonButton");
    }

    private void RefreshCardPage()
    {
        productCards.ItemsSource = cardsVisible ? resultRows : null;
        cardPageLabel.Text = ShopUi.Text("Page ", "पेज ") + (cardPage + 1);
        previousCards.IsEnabled = cardPage > 0;
        nextCards.IsEnabled = moreProducts;
        cardScroll.ScrollToTop();
    }

    private async void PreviousCardsClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || searchReading || cardPage == 0) return;
        cardPage--;
        await SearchAsync();
    }

    private async void NextCardsClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || searchReading || !moreProducts) return;
        cardPage++;
        await SearchAsync();
    }

    private sealed record HierarchyOption(long? Id, string Name);
    private sealed record BrandOption(string? Key, string Name);

    private void BindHierarchy()
    {
        bindingHierarchy = true;
        try
        {
            var chosen = hierarchy.FirstOrDefault(r => r.Id == currentCategory);
            var parent = hierarchy.FirstOrDefault(r => r.Id == chosen?.ParentId);
            var grandparent = hierarchy.FirstOrDefault(r => r.Id == parent?.ParentId);
            long? group = chosen?.Depth switch { 1 => chosen.Id, 2 => parent?.Id, 3 => grandparent?.Id, _ => null };
            long? sub = chosen?.Depth switch { 2 => chosen.Id, 3 => parent?.Id, _ => null };
            long? category = chosen?.Depth == 3 ? chosen.Id : null;
            BindChoice(groupChoice, null, 1, group, true);
            BindChoice(subGroupChoice, group, 2, sub, group.HasValue);
            BindChoice(categoryChoice, sub, 3, category, sub.HasValue);
            var options = new List<BrandOption> { new(null, ShopUi.Text("All", "सभी")) };
            options.AddRange(brands.Select(s => new BrandOption(s, s.Length == 0 ? ShopUi.Text("No brand", "बिना ब्रांड") : s)));
            brandChoice.ItemsSource = options;
            brandChoice.SelectedItem = options.FirstOrDefault(o => string.Equals(o.Key, currentBrand, StringComparison.OrdinalIgnoreCase)) ?? options[0];
        }
        finally { bindingHierarchy = false; }
    }

    private void BindChoice(ComboBox box, long? parentId, int depth, long? selected, bool enabled)
    {
        var options = new List<HierarchyOption> { new(null, ShopUi.Text("All", "सभी")) };
        if (enabled)
            options.AddRange(hierarchy.Where(r => r.Depth == depth && r.ParentId == parentId)
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id)
                .Select(r => new HierarchyOption(r.Id, r.Name)));
        box.ItemsSource = options;
        box.SelectedItem = options.FirstOrDefault(r => r.Id == selected) ?? options[0];
        box.IsEnabled = enabled;
    }

    private async void HierarchySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (bindingHierarchy || !Ready || searchReading) return;
        if (ReferenceEquals(sender, brandChoice) && brandChoice.SelectedItem is BrandOption brand)
        {
            await BrowseBrandAsync(brand.Key);
            return;
        }
        if (sender is not ComboBox { SelectedItem: HierarchyOption option }) return;
        long? id = option.Id;
        if (!id.HasValue && ReferenceEquals(sender, subGroupChoice))
            id = (groupChoice.SelectedItem as HierarchyOption)?.Id;
        else if (!id.HasValue && ReferenceEquals(sender, categoryChoice))
            id = (subGroupChoice.SelectedItem as HierarchyOption)?.Id;
        await BrowseCategoryAsync(id);
    }

    private async Task BrowseBrandAsync(string? brand)
    {
        if (!Ready || searchReading) return;
        currentBrand = brand;
        favouritesOnly = false;
        popular = false;
        cardPage = 0;
        search.Clear();
        searchVersion++;
        await SearchAsync();
    }

    private async Task BrowseCategoryAsync(long? id)
    {
        if (!Ready || searchReading) return;
        if (currentCategory != id) currentBrand = null;
        currentCategory = id;
        favouritesOnly = false;
        popular = false;
        categoryPage = cardPage = 0;
        search.Clear();
        searchVersion++;
        ShowCatalogueView(true);
        await SearchAsync();
    }

    private async void CategoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PosCategoryDisplay tile }) await BrowseCategoryAsync(tile.Id);
    }
    private async void FavouriteItemsClick(object sender, RoutedEventArgs e) => await BrowseFavouritesAsync();

    private async Task BrowseFavouritesAsync()
    {
        if (!Ready || searchReading) return;
        currentCategory = null;
        currentBrand = null;
        popular = false;
        favouritesOnly = true;
        categoryPage = cardPage = 0;
        search.Clear();
        searchVersion++;
        ShowCatalogueView(true);
        await SearchAsync();
    }

    private async void ToggleFavouriteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PosProductDisplay row }) await ToggleFavouriteAsync(row);
    }

    private async Task ToggleFavouriteAsync(PosProductDisplay row)
    {
        if (!Ready || searchReading || !resultRows.Contains(row)) return;
        if (!favourites.TryToggle(row.Source.Id))
        {
            status.Text = ShopUi.Text("Could not save favourites. Limit: 100 items.", "पसंदीदा सेव नहीं हुए। अधिकतम 100 सामान।");
            return;
        }
        if (favouritesOnly) cardPage = 0;
        await SearchAsync();
    }

    private async void PopularItemsClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || searchReading) return;
        currentCategory = null;
        currentBrand = null;
        favouritesOnly = false;
        popular = true;
        categoryPage = cardPage = 0;
        search.Clear();
        searchVersion++;
        ShowCatalogueView(true);
        await SearchAsync();
    }

    private async void AllCategoriesClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || searchReading) return;
        currentBrand = null;
        await BrowseCategoryAsync(null);
    }
    private async void UpCategoryClick(object sender, RoutedEventArgs e) => await BrowseCategoryAsync(parentCategory);
    private async void UncategorizedClick(object sender, RoutedEventArgs e) => await BrowseCategoryAsync(0);
    private async void PreviousCategoriesClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || searchReading || categoryPage == 0) return;
        categoryPage--;
        await SearchAsync();
    }
    private async void NextCategoriesClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || searchReading || !moreCategories) return;
        categoryPage++;
        await SearchAsync();
    }

    private static System.Windows.Media.ImageSource? DecodePhoto(byte[]? photo)
    {
        if (photo is null) return null;
        try
        {
            using var stream = new System.IO.MemoryStream(photo, writable: false);
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 96;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    private void ListViewClick(object sender, RoutedEventArgs e)
    {
        if (Ready)
        {
            ShowCatalogueView(false);
            ShopUi.RememberPosView(false);
        }
    }

    private void CardViewClick(object sender, RoutedEventArgs e)
    {
        if (Ready)
        {
            ShowCatalogueView(true);
            ShopUi.RememberPosView(true);
        }
    }

    private async void CardOptionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PosProductDisplay row })
            await OpenProductAsync(row, forceQuantity: true);
    }

    private static bool NeedsQuantity(string baseCode) =>
        OwnerPreviewSession.StandardUnits.Any(u => u.Code == baseCode && u.Dimension is "Mass" or "Volume" or "Length");

    private async Task OpenProductAsync(PosProductDisplay row, bool forceQuantity)
    {
        if (!Ready || searchReading) return;
        busy = true;
        searchVersion++;
        searchTimer.Stop();
        products.IsEnabled = productCards.IsEnabled = false;
        try
        {
            var result = await workspace.ReadPosPreviewProductAsync(row.Source.Id);
            if (!Accepted(result) || result.Value is not { } data) return;
            if (data.Revision != row.Source.Revision)
            {
                status.Text = ShopUi.Text("Product changed. Search again before adding.", "सामान का भाव या जानकारी बदली है। दोबारा खोजें।");
                return;
            }
            var unit = data.Units.Single(u => u.IsBase);
            long ticks = unit.TicksPerUnit;
            if (forceQuantity || NeedsQuantity(unit.UnitCode))
            {
                var choice = ReadQuantityDialog(data.Name, data.Units, unit, "1",
                    (u, amount) => data.Select(u.Id).QuoteGross(amount), adding: true);
                if (choice is not { } picked) return;
                unit = picked.Unit;
                ticks = picked.Ticks;
            }
            cart.Add(data.Select(unit.Id), ticks);
            RefreshCart();
            HighlightAdded(data.Id, unit.Id);
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
        finally
        {
            products.IsEnabled = productCards.IsEnabled = true;
            busy = false;
            if (AccessDenied) Close();
            else search.Focus();
        }
    }

    private (StagedProductUnit Unit, long Ticks)? ReadQuantityDialog(string name,
        IReadOnlyList<StagedProductUnit> choices, StagedProductUnit initial, string initialQuantity,
        Func<StagedProductUnit, long, long?> quote, bool adding, string? baseCode = null)
    {
        var dialog = new Window
        {
            Title = ShopUi.Text("Unit and quantity", "इकाई और मात्रा"),
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(420, SystemParameters.WorkArea.Width),
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            FontFamily = FontFamily,
            FontSize = 16,
            Background = ThemePalette.Get("Surface")
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 20, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = ShopUi.Text("Unit", "इकाई"), Margin = new Thickness(0, 12, 0, 4) });
        var displayed = choices.Select(u => new PosUnitDisplay(u, baseCode ?? choices.FirstOrDefault(b => b.IsBase)?.UnitCode)).ToArray();
        var unitBox = new ComboBox
        {
            ItemsSource = displayed,
            DisplayMemberPath = "Label",
            SelectedItem = displayed.Single(u => u.Source.Id == initial.Id),
            IsEnabled = choices.Count > 1,
            MinHeight = 42,
            Style = (Style)FindResource("CommonComboBox")
        };
        panel.Children.Add(unitBox);
        panel.Children.Add(new TextBlock { Text = ShopUi.Text("Quantity", "मात्रा"), Margin = new Thickness(0, 12, 0, 4) });
        var amount = new TextBox
        {
            Text = initialQuantity,
            MaxLength = 24,
            MinHeight = 48,
            FontSize = 23,
            Style = (Style)FindResource("CommonTextBox")
        };
        panel.Children.Add(amount);
        var shortcuts = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(shortcuts);
        var summary = new TextBlock { Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        panel.Children.Add(summary);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = ShopUi.Text("Cancel", "वापस"), IsCancel = true, MinHeight = 44, Style = (Style)FindResource("CommonButton") };
        var confirm = new Button
        {
            Content = adding ? ShopUi.Text("Add to bill", "बिल में जोड़ें") : ShopUi.Text("Update", "बदलें"),
            IsDefault = true,
            MinHeight = 44,
            Margin = new Thickness(8, 0, 0, 0),
            Style = (Style)FindResource("CommonPrimaryButton")
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        (StagedProductUnit Unit, long Ticks)? approved = null;
        void Update()
        {
            approved = null;
            confirm.IsEnabled = false;
            try
            {
                if (unitBox.SelectedItem is not PosUnitDisplay choice) return;
                var unit = choice.Source;
                long ticks = QuantityConversion.ParseScaled(amount.Text, unit.TicksPerUnit, QuantityConversion.MaximumQuantityTicks);
                if (ticks <= 0) throw new ArgumentException(ShopUi.Text("Enter quantity greater than zero.", "मात्रा शून्य से अधिक भरें।"));
                long gross = quote(unit, ticks) ?? throw new ArgumentException(ShopUi.Text("Set a selling price first.", "पहले भाव भरें।"));
                summary.Foreground = ThemePalette.Get("Primary");
                summary.Text = ShopUi.Text("Amount: ", "रकम: ") + Money(gross);
                approved = (unit, ticks);
                confirm.IsEnabled = true;
            }
            catch (ArgumentException ex)
            {
                summary.Foreground = ThemePalette.Get("ErrorText");
                summary.Text = ex.Message;
            }
        }
        void RefreshShortcuts()
        {
            shortcuts.Children.Clear();
            if (unitBox.SelectedItem is not PosUnitDisplay { Source: { UnitCode: "KG" or "G" } unit }) return;
            foreach (int grams in new[] { 100, 250, 500, 750, 1000 })
            {
                decimal value = unit.UnitCode == "KG" ? grams / 1000m : grams;
                string text = QuantityConversion.FormatQuantity(value);
                try
                {
                    long ticks = QuantityConversion.ParseScaled(text, unit.TicksPerUnit, QuantityConversion.MaximumQuantityTicks);
                    if (quote(unit, ticks) is null) continue;
                }
                catch (ArgumentException) { continue; }
                var button = new Button
                {
                    Content = grams == 1000 ? "1 kg" : grams + " g",
                    MinHeight = 40,
                    Margin = new Thickness(0, 0, 5, 5),
                    Style = (Style)FindResource("CommonButton")
                };
                button.Click += (_, _) => amount.Text = text;
                shortcuts.Children.Add(button);
            }
        }
        amount.TextChanged += (_, _) => Update();
        unitBox.SelectionChanged += (_, _) =>
        {
            RefreshShortcuts();
            Update();
        };
        confirm.Click += (_, _) =>
        {
            Update();
            if (approved.HasValue) dialog.DialogResult = true;
        };
        dialog.Loaded += (_, _) => PageElements.FocusAndSelect(amount);
        RefreshShortcuts();
        Update();
        return dialog.ShowDialog() == true ? approved : null;
    }

    private void EditLineQuantityClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PosLineDisplay row }) EditCartLineQuantity(row);
    }

    private void EditCartLineQuantity(PosLineDisplay row)
    {
        if (!Ready) return;
        int index = FindCartLine(row);
        if (index < 0) return;
        busy = true;
        try
        {
            var line = cart.Lines[index];
            var choice = ReadQuantityDialog(row.Name, [line.Match.Unit], line.Match.Unit, row.Quantity,
                (_, ticks) => line.Match.QuoteGross(ticks), adding: false, baseCode: line.Match.BaseUnitCode);
            if (choice is { } picked)
            {
                cart.ChangeQuantity(index, picked.Ticks);
                RefreshCart();
                basket.SelectedIndex = index;
            }
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
        finally
        {
            busy = false;
            search.Focus();
        }
    }

    private async void QuickAddClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PosProductDisplay row })
            await OpenProductAsync(row, forceQuantity: false);
    }

    private void UpdateCustomerHeader()
    {
        customerExpander.Header = customerChoice.SelectedItem is CustomerDisplay customer
            ? customer.Source.Name + " • F4" : ShopUi.Text("Walk-in customer • F4", "सामान्य ग्राहक • F4");
    }

    private int FindCartLine(PosLineDisplay row)
    {
        for (int i = 0; i < cart.Lines.Count; i++)
        {
            if (cart.Lines[i].Match.ProductId == row.Source.Match.ProductId &&
                cart.Lines[i].Match.Unit.Id == row.Source.Match.Unit.Id) return i;
        }
        return -1;
    }

    private void IncreaseLineClick(object sender, RoutedEventArgs e) => AdjustLine(sender, true);
    private void DecreaseLineClick(object sender, RoutedEventArgs e) => AdjustLine(sender, false);

    private void AdjustLine(object sender, bool increase)
    {
        if (!Ready || sender is not Button { DataContext: PosLineDisplay row }) return;
        int index = FindCartLine(row);
        if (index < 0) return;
        var line = cart.Lines[index];
        long step = line.Match.Unit.TicksPerUnit;
        try
        {
            if (!increase && line.QuantityTicks < step)
            {
                status.Text = ShopUi.Text("Use F6 for a fractional quantity, or remove the line.", "कम मात्रा के लिए F6 दबाएं या सामान हटाएं।");
                basket.SelectedIndex = index;
                EditCartLineQuantity(row);
                return;
            }
            long next = checked(line.QuantityTicks + (increase ? step : -step));
            if (next == 0) cart.RemoveAt(index);
            else cart.ChangeQuantity(index, next);
            RefreshCart();
            if (next > 0) basket.SelectedIndex = index;
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
    }

    private void RemoveRowClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || sender is not Button { DataContext: PosLineDisplay row }) return;
        int index = FindCartLine(row);
        if (index < 0) return;
        cart.RemoveAt(index);
        RefreshCart();
    }

    private async Task ScanAsync()
    {
        if ((!Ready && !scanning) || AccessDenied)
        {
            status.Text = "Finish the current operation, then submit the retained search text.";
            return;
        }
        string term = search.Text.Trim();
        if (term.Length == 0)
        {
            if (Ready) await SearchAsync();
            return;
        }
        if (scanQueue.Count >= 64)
        {
            status.Text = "Scan queue full. Input retained; submit it again after the queue drains.";
            return;
        }
        scanQueue.Enqueue(term);
        search.Clear();
        if (scanning) return;
        scanning = busy = true;
        string? find = null;
        try
        {
            while (scanQueue.TryDequeue(out string? input))
            {
                if (!workspace.HasProductScope || workspace.SelectedBusiness != scope || AccessDenied)
                {
                    RecordScanIssue(input);
                    while (scanQueue.TryDequeue(out string? pending)) RecordScanIssue(pending);
                    break;
                }
                try
                {
                    var result = await workspace.ScanPosPreviewAsync(input);
                    if (!Accepted(result))
                    {
                        RecordScanIssue(input);
                        continue;
                    }
                    if (result.Value is { } match)
                    {
                        cart.Add(match, match.Unit.TicksPerUnit);
                        RefreshCart();
                        HighlightAdded(match.ProductId, match.Unit.Id);
                    }
                    else if (scanQueue.Count == 0 && search.Text.Length == 0 && !input.All(char.IsDigit))
                        find = input;
                    else RecordScanIssue(input);
                }
                catch (ArgumentException) { RecordScanIssue(input); }
                catch (InvalidOperationException) { RecordScanIssue(input); }
            }
        }
        finally
        {
            scanning = busy = false;
            if (AccessDenied) Close();
        }
        if (!Ready) return;
        if (find is not null && search.Text.Length == 0)
        {
            search.Text = find;
            await SearchAsync();
        }
        if (scanIssueCount > 0)
            status.Text = scanIssueCount + ShopUi.Text(" scanned inputs not added: ", " स्कैन किए सामान नहीं जुड़े: ") +
                string.Join(", ", scanIssues) + ShopUi.Text(". Review before payment.", "। भुगतान से पहले बिल जांचें।");
        search.Focus();
    }

    private void RecordScanIssue(string input)
    {
        scanIssueCount++;
        System.Media.SystemSounds.Exclamation.Play();
        if (scanIssues.Count == 8) scanIssues.RemoveAt(0);
        scanIssues.Add(input);
    }

    private void HighlightAdded(long productId, long unitId)
    {
        var row = cartRows.FirstOrDefault(r => r.Source.Match.ProductId == productId && r.Source.Match.Unit.Id == unitId);
        if (row is null) return;
        basket.SelectedItem = row;
        basket.ScrollIntoView(row);
        status.Text = ShopUi.Text("Added: ", "बिल में जुड़ा: ") + row.Name + " • " + row.Quantity + " " + row.Unit;
    }

    private void RefreshCart()
    {
        // The cart engine owns order and values. Preserve unchanged row objects and
        // remove/replace only affected rows instead of resetting the entire grid.
        for (int i = cartRows.Count - 1; i >= 0; i--)
        {
            var old = cartRows[i].Source.Match;
            if (!cart.Lines.Any(l => l.Match.ProductId == old.ProductId && l.Match.Unit.Id == old.Unit.Id))
                cartRows.RemoveAt(i);
        }
        for (int i = 0; i < cart.Lines.Count; i++)
        {
            var line = cart.Lines[i];
            if (i == cartRows.Count) cartRows.Add(new(line));
            else if (cartRows[i].Source != line) cartRows[i] = new(line);
        }
        total.Text = Money(cart.TotalPaise);
        billCount.Text = cart.Lines.Count + ShopUi.Text(" items", " सामान");
        paymentButton.IsEnabled = cart.Lines.Count > 0;
        SetCashPayment();
        settlement.Text = "";
        status.Text = (Operational ? "Billing • " : "Preview only • ") +
            (cart.Lines.Count == 0 ? "Cart is empty. Scan or select a product." : cart.Lines.Count + " cart lines.");
    }

    private bool RoundCash => scope.Currency == "INR" && paymentPreset == cashMode;

    private long PaymentPayable => CashRoundOff.SalePayable(cart.TotalPaise, scope.Currency, RoundCash);

    private void SetCashPayment()
    {
        // Keep the cart usable even for a tiny sale that cannot be rounded to
        // zero. The cash quote rejects it; the UPI preset remains available.
        long amount = cart.TotalPaise;
        if (scope.Currency == "INR" && amount >= 50)
            amount = CashRoundOff.SalePayable(amount, scope.Currency, true);
        cash.Text = ProductApplicationService.FormatPrice(amount);
        tender.Text = cash.Text;
        cashTenderIsSuggested = true;
        upi.Text = "0.00";
        upiConfirmed.IsChecked = creditConfirmed.IsChecked = false;
    }

    private void FullCash(object sender, RoutedEventArgs e)
    {
        if (!paymentOpen) return;
        SetPaymentPreset(cashMode);
        SetCashPayment();
        PageElements.FocusAndSelect(tender);
    }

    private void FullUpi(object sender, RoutedEventArgs e)
    {
        if (!paymentOpen) return;
        SetPaymentPreset(upiMode);
        upi.Text = ProductApplicationService.FormatPrice(cart.TotalPaise);
        cash.Text = tender.Text = "0.00";
        upiConfirmed.IsChecked = creditConfirmed.IsChecked = false;
        upiConfirmed.Focus();
    }

    private void MixedPayment(object sender, RoutedEventArgs e)
    {
        if (!paymentOpen) return;
        SetPaymentPreset(mixedMode);
        cash.Text = upi.Text = tender.Text = "0.00";
        upiConfirmed.IsChecked = creditConfirmed.IsChecked = false;
        PageElements.FocusAndSelect(cash);
    }

    private bool CanChooseCustomer => !customerReading && !AccessDenied && workspace.HasProductScope &&
        workspace.SelectedBusiness == scope && (Ready || paymentOpen);

    private async void CustomerSearchClick(object sender, RoutedEventArgs e)
    {
        if (!CanChooseCustomer) return;
        string term = customerSearch.Text.Trim();
        if (term.Length < 2)
        {
            customerStatus.Text = ShopUi.Text("Enter at least two characters.", "नाम या नंबर के कम से कम दो अक्षर भरें।");
            return;
        }
        bool inPayment = paymentOpen;
        if (!inPayment) busy = true;
        customerReading = true;
        customerPanel.IsEnabled = false;
        paymentCustomerUpdate?.Invoke();
        try
        {
            customerChoice.ItemsSource = null;
            var result = await workspace.SearchCheckoutCustomersAsync(scope, term);
            if (!Accepted(result))
            {
                customerStatus.Text = result.Message ?? ShopUi.Text("Customer search unavailable.", "ग्राहक खोज नहीं सके।");
                return;
            }
            customerChoice.ItemsSource = result.Value.Take(50).Select(p => new CustomerDisplay(p)).ToArray();
            customerStatus.Text = result.Value.Count == 0 ? ShopUi.Text("No matching customer.", "ग्राहक नहीं मिला।") :
                result.Value.Count > 50 ? ShopUi.Text("More than 50 matches; refine search.", "50 से अधिक ग्राहक मिले। पूरा नाम या नंबर लिखें।") :
                ShopUi.Text("Choose customer.", "ग्राहक चुनें।");
        }
        finally
        {
            customerReading = false;
            customerPanel.IsEnabled = !AccessDenied;
            if (!inPayment) busy = false;
            paymentCustomerUpdate?.Invoke();
            if (AccessDenied && !inPayment) Close();
        }
        if (!AccessDenied && customerChoice.Items.Count > 0)
        {
            if (customerChoice.Items.Count == 1)
            {
                customerChoice.SelectedIndex = 0;
                customerExpander.IsExpanded = false;
                if (inPayment) creditDue.Focus();
                else search.Focus();
            }
            else
            {
                customerChoice.Focus();
                customerChoice.IsDropDownOpen = true;
            }
        }
    }

    private void FullCredit(object sender, RoutedEventArgs e)
    {
        if (!paymentOpen || !scope.Modules.HasFlag(ShopModules.CustomerCredit)) return;
        SetPaymentPreset(fullCreditButton);
        cash.Text = upi.Text = tender.Text = "0.00";
        creditConfirmed.IsChecked = true;
        upiConfirmed.IsChecked = false;
        if (customerChoice.SelectedItem is null)
        {
            customerExpander.IsExpanded = true;
            customerSearch.Focus();
        }
        else creditDue.Focus();
    }

    private void CustomerClearClick(object sender, RoutedEventArgs e)
    {
        if (CanChooseCustomer) ResetCustomer();
    }

    private void ResetCustomer()
    {
        customerSearch.Clear();
        customerStatus.Text = "";
        customerChoice.ItemsSource = null;
        creditDue.SelectedDate = null;
        creditConfirmed.IsChecked = false;
        customerExpander.IsExpanded = false;
        UpdateCustomerHeader();
    }

    // The highlighted preset describes the current allocation; it never authorizes posting.
    private void ShowPaymentMode(Button? active, string label)
    {
        foreach (var button in new[] { cashMode, upiMode, mixedMode, fullCreditButton })
        {
            button.Style = (Style)FindResource(button == active ? "CommonPrimaryButton" : "CommonButton");
            System.Windows.Automation.AutomationProperties.SetHelpText(button,
                button == active ? "Current payment allocation" : "Choose payment preset");
        }
        paymentModeLabel.Text = label;
    }

    private void SetPaymentPreset(Button preset)
    {
        paymentPreset = preset;
        splitAmounts.Visibility = preset == mixedMode ? Visibility.Visible : Visibility.Collapsed;
        tenderPanel.Visibility = preset == cashMode || preset == mixedMode ? Visibility.Visible : Visibility.Collapsed;
        cashShortcuts.Visibility = preset == cashMode && scope.Currency == "INR" ? Visibility.Visible : Visibility.Collapsed;
        upiConfirmed.Visibility = preset == upiMode || preset == mixedMode ? Visibility.Visible : Visibility.Collapsed;
        creditPanel.Visibility = scope.Modules.HasFlag(ShopModules.CustomerCredit) &&
            (preset == mixedMode || preset == fullCreditButton) ? Visibility.Visible : Visibility.Collapsed;
        ShowPaymentMode(preset, preset == cashMode ? ShopUi.Text("Cash payment", "नकद पैसे") :
            preset == upiMode ? ShopUi.Text("UPI payment", "UPI से पैसे") :
            preset == fullCreditButton ? ShopUi.Text("Full Udhar", "पूरा उधार") :
            ShopUi.Text("Mixed / partial payment", "कुछ नकद / UPI / उधार"));
    }

    private (long Cash, long Upi, long Tender) ReadPaymentAmounts()
    {
        long max = QuantityConversion.MaximumLinePaise;
        return (QuantityConversion.ParseScaled(cash.Text, 100, max),
            QuantityConversion.ParseScaled(upi.Text, 100, max),
            QuantityConversion.ParseScaled(tender.Text, 100, max));
    }

    private PosSettlement ReadPaymentQuote(long cashAmount, long upiAmount, long received)
    {
        long payable = PaymentPayable;
        bool credit = cashAmount + upiAmount < payable;
        if (!RoundCash && scope.Currency == "INR" && upiAmount == 0 && !credit && cashAmount > 0)
            throw new ArgumentException("Choose Cash for a fully cash-paid bill.");
        if (RoundCash && (upiAmount != 0 || cashAmount != payable))
            throw new ArgumentException("Cash payment must equal the rounded payable amount.");
        if (credit && (!scope.Modules.HasFlag(ShopModules.CustomerCredit) ||
            creditConfirmed.IsChecked != true || customerChoice.SelectedItem is not CustomerDisplay ||
            creditDue.SelectedDate is null))
            throw new ArgumentException("Select a customer in the bill, enter a due date and confirm remaining Udhar.");
        return SaleSettlement.Calculate(payable, cashAmount, upiAmount, received, credit, upiConfirmed.IsChecked == true);
    }

    private PosSettlement? OpenPaymentDialog()
    {
        var dialog = new Window
        {
            Title = Operational ? ShopUi.Text("Receive payment", "पैसे लें") : ShopUi.Text("Payment preview", "पैसे लेने का अभ्यास"),
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(560, SystemParameters.WorkArea.Width),
            MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 24),
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            FontFamily = FontFamily,
            FontSize = 14,
            Background = ThemePalette.Get("Surface")
        };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/BusinessLite.Wpf;component/Themes/ThemeResources.xaml", UriKind.Relative)
        });
        var layout = new DockPanel { Margin = new Thickness(18) };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        var cancel = new Button { Content = ShopUi.Text("Cancel", "वापस"), MinHeight = 48, IsCancel = true, Style = (Style)FindResource("CommonButton"), Margin = new Thickness(0, 0, 8, 0) };
        var confirm = new Button { Content = Operational ? ShopUi.Text("Save bill (F8)", "बिल बनाएं (F8)") : ShopUi.Text("Verify preview (F8)", "अभ्यास जांचें (F8)"), MinHeight = 52, FontSize = 17, Style = (Style)FindResource("CommonPrimaryButton") };
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        layout.Children.Add(actions);
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = ShopUi.Text("Bill total", "बिल के कुल पैसे"), Foreground = ThemePalette.Get("Muted") });
        var payableText = new TextBlock
        {
            Text = Money(cart.TotalPaise),
            FontSize = 30,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemePalette.Get("Primary")
        };
        content.Children.Add(payableText);
        var roundOffText = new TextBlock { Foreground = ThemePalette.Get("Muted"), TextWrapping = TextWrapping.Wrap };
        content.Children.Add(roundOffText);
        var customerHome = (Panel)customerPanel.Parent;
        int customerIndex = customerHome.Children.IndexOf(customerPanel);
        layout.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        SetCashPayment();
        SetPaymentPreset(cashMode);
        PosSettlement? approved = null;
        void Update()
        {
            paymentValidation.Text = "";
            paymentValidation.Visibility = Visibility.Collapsed;
            confirm.IsEnabled = false;
            if (customerReading || AccessDenied) return;
            bool amountsRead = false;
            try
            {
                var (cashAmount, upiAmount, received) = ReadPaymentAmounts();
                amountsRead = true;
                long payable = PaymentPayable;
                payableText.Text = Money(payable);
                long adjustment = payable - cart.TotalPaise;
                roundOffText.Text = adjustment == 0 ? "" :
                    ShopUi.Text("Bill: ", "सामान की कीमत: ") + ProductApplicationService.FormatPrice(cart.TotalPaise) +
                    ShopUi.Text(" | Round off: ", " | राउंड ऑफ: ") + ProductApplicationService.FormatPrice(adjustment);
                long outstanding = payable - cashAmount - upiAmount;
                if (outstanding < 0)
                {
                    ShowPaymentMode(null, ShopUi.Text("Payment exceeds bill total", "बिल से ज्यादा रकम भरी है"));
                    paymentSummary.Text = ShopUi.Text("Reduce the payment amounts.", "भरी हुई रकम कम करें।");
                }
                else
                {
                    SetPaymentPreset(paymentPreset ?? cashMode);
                    paymentSummary.Text = (received < cashAmount
                        ? ShopUi.Text("Cash short: ", "और नकद लें: ") + scope.Currency + " " + ProductApplicationService.FormatPrice(cashAmount - received)
                        : ShopUi.Text("Change: ", "वापस दें: ") + scope.Currency + " " + ProductApplicationService.FormatPrice(received - cashAmount)) +
                        ShopUi.Text("\nOutstanding: ", "\nउधार बाकी: ") + scope.Currency + " " + ProductApplicationService.FormatPrice(outstanding);
                }
                _ = ReadPaymentQuote(cashAmount, upiAmount, received);
                confirm.IsEnabled = true;
            }
            catch (ArgumentException ex)
            {
                paymentValidation.Text = ex.Message;
                paymentValidation.Visibility = Visibility.Visible;
                if (!amountsRead)
                {
                    ShowPaymentMode(null, ShopUi.Text("Review payment amounts", "रकम जांचें"));
                    paymentSummary.Text = ShopUi.Text("Enter valid amounts.", "सही रकम भरें।");
                }
            }
        }
        void TextChanged(object sender, TextChangedEventArgs e) => Update();
        void CheckedChanged(object sender, RoutedEventArgs e) => Update();
        void DateChanged(object? sender, SelectionChangedEventArgs e) => Update();
        cash.TextChanged += TextChanged;
        upi.TextChanged += TextChanged;
        tender.TextChanged += TextChanged;
        upiConfirmed.Checked += CheckedChanged;
        upiConfirmed.Unchecked += CheckedChanged;
        creditConfirmed.Checked += CheckedChanged;
        creditConfirmed.Unchecked += CheckedChanged;
        creditDue.SelectedDateChanged += DateChanged;
        confirm.Click += (_, _) =>
        {
            if (customerReading || AccessDenied) return;
            try
            {
                var (cashAmount, upiAmount, received) = ReadPaymentAmounts();
                approved = ReadPaymentQuote(cashAmount, upiAmount, received);
                dialog.DialogResult = true;
            }
            catch (ArgumentException) { Update(); }
        };
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F8)
            {
                e.Handled = true;
                if (!e.IsRepeat && confirm.IsEnabled) confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, confirm));
            }
        };
        dialog.Loaded += (_, _) => PageElements.FocusAndSelect(tender);
        dialog.Closing += (_, e) =>
        {
            if (customerReading) e.Cancel = true;
        };
        paymentHost.Child = null;
        customerHome.Children.Remove(customerPanel);
        content.Children.Add(customerPanel);
        customerPanel.IsEnabled = true;
        content.Children.Add(paymentFields);
        dialog.Content = layout;
        paymentOpen = true;
        paymentCustomerUpdate = Update;
        try
        {
            Update();
            return dialog.ShowDialog() == true ? approved : null;
        }
        finally
        {
            paymentOpen = false;
            paymentCustomerUpdate = null;
            content.Children.Remove(customerPanel);
            customerHome.Children.Insert(customerIndex, customerPanel);
            customerPanel.IsEnabled = false;
            cash.TextChanged -= TextChanged;
            upi.TextChanged -= TextChanged;
            tender.TextChanged -= TextChanged;
            upiConfirmed.Checked -= CheckedChanged;
            upiConfirmed.Unchecked -= CheckedChanged;
            creditConfirmed.Checked -= CheckedChanged;
            creditConfirmed.Unchecked -= CheckedChanged;
            creditDue.SelectedDateChanged -= DateChanged;
            content.Children.Remove(paymentFields);
            paymentHost.Child = paymentFields;
        }
    }

    private async Task ShowPaymentAsync()
    {
        if (!Ready) return;
        busy = true;
        customerPanel.IsEnabled = autoPrint.IsEnabled = false;
        try
        {
            if (Operational)
            {
                var pending = await workspace.ResolveSaleAsync(scope);
                if (!Accepted(pending)) return;
                if (pending.Value is { } prior)
                {
                    await ConfirmOutcomeAsync(prior);
                    return;
                }
            }
            if (scanIssueCount > 0)
            {
                if (!ActionFeedback.Confirm(this, scanIssueCount + " submitted inputs were not added. Recent: " +
                    string.Join(", ", scanIssues) + ". Have you checked the cart and corrected any missing items?", "Review scan errors")) return;
                scanIssueCount = 0;
                scanIssues.Clear();
            }
            if (cart.Lines.Count == 0) { settlement.Text = "Add an item before payment."; return; }
            var approved = OpenPaymentDialog();
            if (approved is null) return;
            long cashAmount = approved.CashPaise;
            long upiAmount = approved.UpiPaise;
            long received = approved.TenderPaise;
            bool confirmed = upiConfirmed.IsChecked == true;
            var customer = (customerChoice.SelectedItem as CustomerDisplay)?.Source;
            DateOnly? due = null;
            if (approved.OutstandingPaise > 0)
            {
                if (!scope.Modules.HasFlag(ShopModules.CustomerCredit) || creditConfirmed.IsChecked != true ||
                    customer is null || creditDue.SelectedDate is not DateTime selectedDate)
                    throw new ArgumentException("Select a customer, due date and confirm remaining Udhar.");
                due = DateOnly.FromDateTime(selectedDate);
            }
            var result = await workspace.ValidatePosPreviewCheckoutAsync(cart.Lines, cart.TotalPaise,
                cashAmount, upiAmount, received, confirmed, customer?.Id, due, RoundCash);
            if (!Accepted(result) || result.Value is not { } quote)
            {
                settlement.Text = result.Message ?? "Checkout could not be verified.";
                return;
            }
            if (!Operational)
            {
                settlement.Text = "Verified preview • Change " + scope.Currency + " " + ProductApplicationService.FormatPrice(quote.ChangePaise) +
                    " • Udhar " + ProductApplicationService.FormatPrice(quote.OutstandingPaise) + " • Not posted";
                return;
            }
            if (quote != approved)
            {
                settlement.Text = "Payment details changed. Review payment again before saving.";
                return;
            }
            var posted = await workspace.PostSaleAsync(scope, cart.Lines, cart.TotalPaise, cashAmount,
                upiAmount, received, confirmed, customer?.Id, due);
            if (Accepted(posted) && posted.Value is { } outcome)
                await ConfirmOutcomeAsync(outcome, freshSale: true, change: quote.ChangePaise);
            else settlement.Text = posted.Message ?? "Checkout not confirmed. Press F8 to resolve.";
        }
        catch (ArgumentException ex) { settlement.Text = ex.Message; }
        finally
        {
            customerPanel.IsEnabled = true;
            autoPrint.IsEnabled = printChoice is not null;
            busy = false;
            if (AccessDenied) Close();
            else if (cart.Lines.Count == 0) search.Focus();
        }
    }

    private async Task ResolveOnOpenAsync()
    {
        if (!Ready) return;
        busy = true;
        try
        {
            var result = await workspace.ResolveSaleAsync(scope);
            if (Accepted(result) && result.Value is { } pending)
                await ConfirmOutcomeAsync(pending);
        }
        finally { busy = false; if (AccessDenied) Close(); }
    }

    private async Task ConfirmOutcomeAsync(PendingSale pending, bool freshSale = false, long change = 0)
    {
        string text = pending.Receipt is { } receipt
            ? $"Invoice {receipt.Series}-{receipt.Number} saved: {scope.Currency} {ProductApplicationService.FormatPrice(receipt.TotalPaise)}."
            : "No invoice was committed for the pending request. Review the cart before starting another sale.";
        // A recovered request may already have printed before a crash. Never auto-print it.
        bool printNow = freshSale && pending.Receipt is not null && autoPrint.IsChecked == true && printChoice is not null;
        if (freshSale && pending.Receipt is not null && change > 0)
            text += " Return change: " + scope.Currency + " " + ProductApplicationService.FormatPrice(change) + ".";
        // Only recovered or ambiguous outcomes require an interruption. A normal
        // committed checkout is acknowledged first, then displayed in the bill.
        if (!freshSale || pending.Receipt is null)
            ActionFeedback.Notify(this, text, "Checkout result", pending.Receipt is not null);
        var acknowledged = await workspace.AcknowledgeSaleAsync(scope, pending);
        if (Accepted(acknowledged))
        {
            if (pending.Receipt is not null) { cart.Clear(); ResetCustomer(); RefreshCart(); }
            settlement.Text = text;
            if (pending.Receipt is not null) status.Text = text;
            if (printNow && pending.Receipt is { } committed && printChoice is { } choice)
                await PreparePrintAsync(committed.Id, choice);
        }
    }

    private async Task PreparePrintAsync(long id, InvoiceHistoryWindow.PrintChoice choice)
    {
        // Only an acknowledged, committed invoice can enter the in-memory queue.
        // Read and authorize its immutable snapshot before releasing the checkout.
        try
        {
            if (printQueue.Count >= 8)
                throw new InvalidOperationException("Print queue is full.");
            var printerResult = await workspace.ReadPrinterAsync(scope);
            AccessDenied = printerResult.Error == ProductOperationError.AccessDenied;
            if (!printerResult.Succeeded || !string.Equals(printerResult.Value, choice.Printer, StringComparison.Ordinal))
                throw new InvalidOperationException("Configured printer changed or is unavailable.");
            var result = await workspace.ReadPostedInvoiceAsync(scope, id);
            AccessDenied = result.Error == ProductOperationError.AccessDenied;
            if (!result.Succeeded || result.Value is not { } invoice)
                throw new InvalidOperationException("Posted receipt unavailable.");
            printQueue.Enqueue(new(invoice, choice));
            printStatus.Text = "Print pending: " + invoice.Number;
            if (!printing) _ = DrainPrintQueueAsync();
        }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            StopAutoPrint("Invoice saved; automatic print not queued. Check printer and reprint from Order Management.");
        }
    }

    private async Task DrainPrintQueueAsync()
    {
        printing = true;
        try
        {
            while (printQueue.TryDequeue(out var job))
            {
                printStatus.Text = "Printing " + job.Invoice.Number + " | waiting: " + printQueue.Count;
                try
                {
                    // No live workspace/session calls from the print worker.
                    // A driver failure cannot alter financial records.
                    await Task.Run(() => InvoicePrinter.Print(job.Invoice, job.Choice.Layout, job.Choice.Printer, job.Choice.Paper));
                    printStatus.Text = "Print job submitted to Windows: " + job.Invoice.Number;
                }
                catch (Exception ex)
                {
                    BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                        BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
                    string notSubmitted = string.Join(", ", printQueue.Select(x => x.Invoice.Number));
                    printQueue.Clear();
                    StopAutoPrint("Print uncertain: " + job.Invoice.Number +
                        (notSubmitted.Length == 0 ? "" : ". Not submitted: " + notSubmitted) +
                        ". Invoices saved; check printer and reprint from Order Management.");
                    return;
                }
            }
        }
        finally
        {
            printing = false;
            if (AccessDenied && !busy && !closed) Close();
        }
    }

    private void StopAutoPrint(string message)
    {
        autoPrint.IsChecked = false;
        autoPrint.IsEnabled = false;
        printChoice = null;
        autoPrint.ToolTip = ShopUi.Text("Auto-print off. Configure printer in Old bills.", "अपने आप प्रिंट बंद है। पुराने बिल में प्रिंटर चुनें।");
        printStatus.Text = message;
    }

    private void InvoiceHistoryClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || !Operational) return;
        if (printing) { printStatus.Text = "Wait for current print submission before opening Order Management."; return; }
        var window = new InvoiceHistoryWindow(workspace, scope) { Owner = this };
        window.ShowDialog();
        if (window.AccessDenied) { AccessDenied = true; Close(); return; }
        if (window.AutoPrintChoice is { } choice)
        {
            printChoice = choice;
            autoPrint.ToolTip = ShopUi.Text("Auto-print: ", "अपने आप प्रिंट: ") + choice.Printer + " • " + choice.Layout;
            autoPrint.IsEnabled = true;
            autoPrint.IsChecked = true;
        }
    }

    private async void PaymentClick(object sender, RoutedEventArgs e) => await ShowPaymentAsync();
    private async void SearchClick(object sender, RoutedEventArgs e) => await ScanAsync();

    private async void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; if (!e.IsRepeat) await ScanAsync(); }
        else if (e.Key == Key.Down && Ready && resultsTerm == search.Text && products.Items.Count > 0)
        {
            e.Handled = true;
            ShowCatalogueView(false);
            if (products.SelectedIndex < 0) products.SelectedIndex = 0;
            products.ScrollIntoView(products.SelectedItem);
            products.Focus();
        }
    }

    private async void ProductGridKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Ready && !e.IsRepeat && products.SelectedItem is PosProductDisplay row)
            await OpenProductAsync(row, forceQuantity: true);
    }

    private void CustomerKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (!e.IsRepeat) CustomerSearchClick(sender, e);
    }
    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (!Ready || basket.SelectedItem is not PosLineDisplay row) return;
        int index = FindCartLine(row);
        if (index < 0) return;
        cart.RemoveAt(index);
        RefreshCart();
        search.Focus();
    }
    private void ClearClick(object sender, RoutedEventArgs e)
    {
        if (Ready && cart.Lines.Count > 0 && ActionFeedback.Confirm(this, "Clear unposted cart?", "Clear cart")) { cart.Clear(); ResetCustomer(); RefreshCart(); }
    }
    private void ExitClick(object sender, RoutedEventArgs e) => Close();
    private async void KeyboardShortcut(object sender, KeyEventArgs e)
    {
        if (PageElements.HandleSearchShortcut(e, search)) return;
        if (e.Key == Key.F4 && Ready && customerPanel.IsVisible)
        {
            e.Handled = true;
            customerExpander.IsExpanded = true;
            PageElements.FocusAndSelect(customerSearch);
        }
        else if (e.Key == Key.F6 && Ready && basket.SelectedItem is PosLineDisplay line)
        {
            e.Handled = true;
            if (!e.IsRepeat) EditCartLineQuantity(line);
        }
        else if (e.Key == Key.Delete && Ready && basket.IsKeyboardFocusWithin && basket.SelectedIndex >= 0)
        {
            e.Handled = true;
            if (!e.IsRepeat) RemoveClick(sender, e);
        }
        else if (e.Key == Key.F8) { e.Handled = true; if (!e.IsRepeat) await ShowPaymentAsync(); }
        else if (e.Key == Key.Escape && !busy) { Close(); e.Handled = true; }
    }

    private sealed record CustomerDisplay(PartyContact Source)
    {
        public string Label => Source.Name + " • " + (Source.Phone ?? "No phone") + " • #" + Source.Id;
    }

    private sealed record PosCategoryDisplay(long Id, string Name, System.Windows.Media.ImageSource? Photo);

    private sealed record PosProductDisplay(StagedProduct Source, string Currency, System.Windows.Media.ImageSource? Photo, bool IsFavourite)
    {
        public string FavouriteGlyph => IsFavourite ? "★" : "☆";
        public string FavouriteLabel => (IsFavourite ? ShopUi.Text("Remove favourite: ", "पसंदीदा से हटाएं: ") :
            ShopUi.Text("Add favourite: ", "पसंदीदा बनाएं: ")) + Name;
        public string Name => Source.Name;
        public string BaseUnitCode => Source.BaseUnitCode;
        public string Price => ProductApplicationService.FormatPrice(Source.SellingPricePaise);
        public string CardPrice => Source.SellingPricePaise.HasValue ? Currency + Price + " / " + BaseUnitCode : ShopUi.Text("Set price", "भाव भरें");
        public bool NeedsQuantity => PosPreviewWindow.NeedsQuantity(BaseUnitCode);
        public string AddLabel => (NeedsQuantity ? ShopUi.Text("Choose quantity: ", "मात्रा चुनें: ") :
            ShopUi.Text("Add ", "बिल में जोड़ें: ")) + Name;
        public string ListAction => ShopUi.Text("Quantity", "मात्रा चुनें");
        public string OptionsLabel => ShopUi.Text("Packing / quantity", "पैकिंग / मात्रा");
    }
    private sealed record PosUnitDisplay(StagedProductUnit Source, string? BaseCode)
    {
        public string Label => Source.Label(BaseCode);
    }
    private sealed record PosLineDisplay(PosPreviewLine Source)
    {
        public string Name => Source.Match.ProductName;
        public string Unit => Source.Match.UnitLabel;
        public string Rate
        {
            get
            {
                try { return ProductApplicationService.FormatPrice(Source.Match.QuoteGross(Source.Match.Unit.TicksPerUnit)); }
                catch (ArgumentException) { return "—"; }
            }
        }
        public string QuantityLabel => ShopUi.Text("Edit quantity: ", "मात्रा बदलें: ") + Name;
        public string IncreaseLabel => ShopUi.Text("Increase quantity: ", "मात्रा बढ़ाएं: ") + Name;
        public string DecreaseLabel => ShopUi.Text("Decrease quantity: ", "मात्रा घटाएं: ") + Name;
        public string RemoveLabel => ShopUi.Text("Remove: ", "हटाएं: ") + Name;
        public string Quantity => QuantityConversion.FormatQuantity((decimal)Source.QuantityTicks / Source.Match.Unit.TicksPerUnit);
        public string Amount => ProductApplicationService.FormatPrice(Source.GrossPaise);
    }
}
