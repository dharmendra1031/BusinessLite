using BusinessLite.Core.Setup;
using System.Globalization;

namespace BusinessLite.WinForms;

internal sealed partial class SetupForm
{
    private readonly Button productsNav=new(){Text="Products"};
    private readonly TextBox productSearch=new(){MaxLength=300};
    private readonly Button productFind=new(){Text="Search"};
    private readonly DataGridView productGrid=new(){ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
        AllowUserToResizeRows=false,MultiSelect=false,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=Color.White,BorderStyle=BorderStyle.FixedSingle,Height=230};
    private readonly Button productAdd=new(){Text="New product"};
    private readonly Button productEdit=new(){Text="Edit selling price"};
    private readonly TextBox productName=new(){MaxLength=300};
    private readonly ComboBox productUnit=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly TextBox productPrice=new(){MaxLength=16};
    private readonly TextBox productSku=new(){MaxLength=128};
    private readonly TextBox productBarcode=new(){MaxLength=128};
    private readonly CheckBox productTrack=new(){Text="Track inventory",AutoSize=true};
    private readonly Button productSave=new(){Text="Save product"};
    private readonly Button productCancel=new(){Text="Cancel"};
    private StagedProduct? editingProduct;

    // A short heading colour transition changes only paint, not layout or input.
    private readonly System.Windows.Forms.Timer headingTimer=new(){Interval=16};
    private Label? animatedHeading;
    private long headingStart;
    private void AnimateHeading(Label heading)
    {
        headingTimer.Stop();animatedHeading=null;
        if(test || !Visible || !SystemInformation.IsMenuAnimationEnabled) return;
        animatedHeading=heading;heading.ForeColor=Muted;
        headingStart=System.Diagnostics.Stopwatch.GetTimestamp();headingTimer.Start();
    }

    private void WireProducts()
    {
        headingTimer.Tick+=(_,_)=>{
            if(animatedHeading is null || animatedHeading.IsDisposed) {headingTimer.Stop();return;}
            double progress=Math.Min(1,System.Diagnostics.Stopwatch.GetElapsedTime(headingStart).TotalMilliseconds/180);
            animatedHeading.ForeColor=Color.FromArgb((int)(Muted.R+(Ink.R-Muted.R)*progress),
                (int)(Muted.G+(Ink.G-Muted.G)*progress),(int)(Muted.B+(Ink.B-Muted.B)*progress));
            if(progress>=1) {headingTimer.Stop();animatedHeading=null;}
        };
        productsNav.Click+=(_,_)=>ProductsPage();
        productFind.Click+=(_,_)=>pendingProductAction=SearchProductsAsync();
        productAdd.Click+=(_,_)=>ProductEditor(null);
        productEdit.Click+=(_,_)=>{
            if(productGrid.SelectedRows.Count==1 && productGrid.SelectedRows[0].Tag is StagedProduct row) ProductEditor(row);
            else status.Text="Select a product to edit its price.";
        };
        productSave.Click+=(_,_)=>pendingProductAction=SaveProductAsync();
        productCancel.Click+=(_,_)=>ProductsPage();
        productGrid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Product",FillWeight=45,MinimumWidth=100});
        productGrid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Unit",FillWeight=16,MinimumWidth=52});
        productGrid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Selling price",FillWeight=25,MinimumWidth=95});
        productGrid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="SKU",FillWeight=24,MinimumWidth=72});
        productGrid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Barcode",FillWeight=30,MinimumWidth=100});
        productGrid.ColumnHeadersHeight=36;productGrid.RowTemplate.Height=34;
        productGrid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        productGrid.GridColor=Color.FromArgb(233,237,244);
        productGrid.DefaultCellStyle.Padding=new Padding(6,0,6,0);
        productGrid.Columns[2].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
        productGrid.EnableHeadersVisualStyles=false;
        productGrid.ColumnHeadersDefaultCellStyle.BackColor=Canvas;productGrid.ColumnHeadersDefaultCellStyle.ForeColor=Ink;
        productGrid.AlternatingRowsDefaultCellStyle.BackColor=Canvas;
        productGrid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(224,236,255);
        productGrid.DefaultCellStyle.SelectionForeColor=Ink;
        productUnit.Items.AddRange(OwnerPreviewSession.StandardUnits.Cast<object>().ToArray());
    }

    private void ClearProductControls()
    {
        productGrid.Rows.Clear();productSearch.Clear();productName.Clear();productPrice.Clear();productSku.Clear();productBarcode.Clear();
        productUnit.SelectedIndex=-1;productTrack.Checked=false;editingProduct=null;
    }

    private bool HasProductScope()=>ownerMode && !signedIn && ownerSession is not null && preview is not null;
    private void ProductsPage()
    {
        if(!HasProductScope()) return;
        var panel=Page("Products");
        var card=Card("My products","Catalogue staging • Up to 100 matches • Billing not enabled",1200);
        var toolbar=Row();
        var searchField=new FlowLayoutPanel {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            FlowDirection=FlowDirection.TopDown,WrapContents=false,Tag=440,Margin=new Padding(0,0,8,0)};
        Field(searchField,"Search name, SKU or barcode",productSearch,420);toolbar.Controls.Add(searchField);
        Primary(toolbar,productFind);productFind.Width=Px(112);productFind.Margin=new Padding(0,Px(26),0,Px(4));
        card.Controls.Add(toolbar);
        productGrid.Tag=1160;productGrid.AccessibleName="Products";card.Controls.Add(productGrid);panel.Controls.Add(card);
        Actions(productAdd,productEdit);AcceptButton=productFind;PrepareKeyboard(productSearch);
        RefreshProducts();
    }

    private void RefreshProducts()
    {
        if(!HasProductScope() || productGrid.Parent is null) return;
        try
        {
            var rows=ownerSession!.SearchStagedProducts(preview!.BusinessId,preview.LocationId,productSearch.Text);
            productGrid.Rows.Clear();
            foreach(var row in rows)
            {
                int index=productGrid.Rows.Add(row.Name,row.BaseUnitCode,PriceText(row.SellingPricePaise),row.Sku??"",row.Barcode??"");
                productGrid.Rows[index].Tag=row;
            }
            status.Text=rows.Count+" product(s) shown.";
        }
        catch(UnauthorizedAccessException) {OwnerLoginPage();status.Text="Owner access denied or expired.";}
        catch { productGrid.Rows.Clear();status.Text="Catalogue unavailable. Check setup and try again."; }
    }

    private static string PriceText(long? price)=>price.HasValue?(price.Value/100m).ToString("0.00",CultureInfo.InvariantCulture):"Not set";
    private void ProductEditor(StagedProduct? row)
    {
        if(!HasProductScope()) return;
        var panel=Page(row is null?"New product":"Edit selling price");
        editingProduct=row;
        if(row is null)
        {
            var fields=Row();
            var identity=Card("Product details","Name and base unit are required.",330);
            Field(identity,"Product name *",productName,294);Field(identity,"Base stock unit *",productUnit,294);
            productUnit.SelectedIndex=0;
            Field(identity,"Item code / SKU (optional)",productSku,294);
            Field(identity,"Barcode (optional)",productBarcode,294);
            fields.Controls.Add(identity);
            var pricing=Card("Pricing & inventory","Set a price per base unit, not per pack.",330);
            Field(pricing,"Selling price ("+preview!.Currency+", optional)",productPrice,294);
            pricing.Controls.Add(new Label {Text="Leave blank if the item is not priced yet.",AutoSize=true,ForeColor=Muted,MaximumSize=new Size(294,0)});
            if(preview.Modules.HasFlag(ShopModules.Inventory))
            {productTrack.Checked=true;pricing.Controls.Add(productTrack);}
            fields.Controls.Add(pricing);panel.Controls.Add(fields);
        }
        else
        {
            var card=Card("Selling price",row.Name+" • "+row.BaseUnitCode,550);
            Field(card,"Price per "+row.BaseUnitCode+" ("+preview!.Currency+", optional)",productPrice,500);
            productPrice.Text=row.SellingPricePaise.HasValue?PriceText(row.SellingPricePaise):"";
            panel.Controls.Add(card);
        }
        Actions(productSave,productCancel);AcceptButton=productSave;PrepareKeyboard(row is null?productName:productPrice);
    }

    private async Task SaveProductAsync()
    {
        if(actionBusy || !HasProductScope() || productPrice.Parent is null) return;
        ClearFieldError();
        if(editingProduct is null && string.IsNullOrWhiteSpace(productName.Text)) {Invalid(productName,"Enter the product name.");return;}
        if(editingProduct is null && productUnit.SelectedItem is not StandardUnit) {Invalid(productUnit,"Select a base unit.");return;}
        if(editingProduct is null)
        {
            try { OwnerPreviewSession.NormalizeBarcode(productBarcode.Text); }
            catch(ArgumentException ex) {Invalid(productBarcode,ex.Message);return;}
        }
        long? paise=null;string value=productPrice.Text.Trim();
        if(value.Length!=0)
        {
            if(!decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out decimal amount) ||
                amount<=0 || amount>1000000000m || decimal.Round(amount,2)!=amount)
            {Invalid(productPrice,"Enter a positive price with at most two decimal places, or leave blank.");return;}
            paise=(long)(amount*100);
        }
        // Capture immutable input on UI thread; worker never touches native controls.
        var scope=preview!;
        var session=ownerSession!;
        var old=editingProduct;
        NewStagedProduct? input=old is null?new(productName.Text,((StandardUnit)productUnit.SelectedItem!).Code,paise,
            productTrack.Parent is not null && productTrack.Checked,productSku.Text,productBarcode.Text):null;
        string? error=null;
        bool denied=false;
        BeginAction(productSave,"Saving…",true);
        try
        {
            await Task.Run(()=>{
                if(input is not null) session.CreateStagedProduct(scope.BusinessId,scope.LocationId,scope.SettingsRevision,input);
                else session.UpdateStagedPrice(scope.BusinessId,scope.LocationId,scope.SettingsRevision,old!.Id,old.Revision,paise);
            });
        }
        catch(UnauthorizedAccessException) {denied=true;error="Owner access denied or expired. Sign in again.";}
        catch(Microsoft.Data.Sqlite.SqliteException ex) when(ex.SqliteErrorCode==19)
        {error="Check the SKU or barcode for duplicates or invalid data. Your entries are retained.";}
        catch(ArgumentException ex) {error=ex.Message;}
        catch {error="Save could not be confirmed. Check the catalogue before retrying.";}
        finally {EndAction(productSave);}
        if(denied) {OwnerLoginPage();status.Text=error!;ShowOutcome(false,"Access denied",error!);return;}
        if(error is not null)
        {
            status.Text=error;SetOutcomeButton(productSave,false);
            try {ShowOutcome(false,"Product not saved",error);}
            finally {ResetOutcomeButton(productSave);}
            return;
        }
        SetOutcomeButton(productSave,true);
        status.Text="Product saved.";
        try {ShowOutcome(true,"Product saved","Your product changes were committed successfully.");}
        finally {ResetOutcomeButton(productSave);}
        ProductsPage();
        if(productGrid.Parent is not null && status.Text.EndsWith("product(s) shown.")) status.Text="Product saved.";
    }

    private async Task SearchProductsAsync()
    {
        if(actionBusy || !HasProductScope() || productGrid.Parent is null) return;
        var scope=preview!;var session=ownerSession!;string query=productSearch.Text;
        IReadOnlyList<StagedProduct>? rows=null;string? error=null;bool denied=false;
        BeginAction(productFind,"Loading…",false);
        try {rows=await Task.Run(()=>session.SearchStagedProducts(scope.BusinessId,scope.LocationId,query));}
        catch(UnauthorizedAccessException) {denied=true;error="Owner access denied or expired.";}
        catch {error="Catalogue could not be loaded. Try again.";}
        finally {EndAction(productFind);}
        if(denied) {OwnerLoginPage();status.Text=error!;ShowOutcome(false,"Access denied",error!);return;}
        if(error is not null)
        {
            productGrid.Rows.Clear();status.Text=error;SetOutcomeButton(productFind,false);
            try {ShowOutcome(false,"Search failed",error);} finally {ResetOutcomeButton(productFind);}
            return;
        }
        productGrid.Rows.Clear();
        foreach(var row in rows!)
        {
            int index=productGrid.Rows.Add(row.Name,row.BaseUnitCode,PriceText(row.SellingPricePaise),row.Sku??"",row.Barcode??"");
            productGrid.Rows[index].Tag=row;
        }
        status.Text=rows!.Count+" product(s) shown.";
    }
}
