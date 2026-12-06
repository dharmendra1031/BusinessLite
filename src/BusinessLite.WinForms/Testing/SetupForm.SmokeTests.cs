using BusinessLite.Core.Setup;
using BusinessLite.Licensing;
using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.WinForms;

internal sealed partial class SetupForm
{
    partial void ReportTestError(Exception ex)
    {
        if (!test) return;
        string? output = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        File.AppendAllText(Path.Combine(output, "diagnostics.txt"), ex.GetType().Name + "\n" + ex.Message + "\n" + ex.StackTrace + "\n");
    }

    private void CaptureScreen(string name)
    {
        CaptureAtCurrentSize(name);
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE"))) return;
        var original = Size;
        try
        {
            Size = new Size(Px(800), Px(600)); PerformLayout(); FitPage();
            CaptureAtCurrentSize(name + "-compact");
            Size = new Size(Px(680), Px(500)); PerformLayout(); FitPage();
            CaptureAtCurrentSize(name + "-narrow");
        }
        finally { Size = original; PerformLayout(); FitPage(); }
    }

    private void CaptureAtCurrentSize(string name)
    {
        string? output = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        PerformLayout(); Application.DoEvents();
        File.AppendAllText(Path.Combine(output, "display-metrics.txt"), $"{name}; dpi={DeviceDpi}; window={Width}x{Height}; client={ClientSize.Width}x{ClientSize.Height}; workArea={Screen.FromControl(this).WorkingArea.Width}x{Screen.FromControl(this).WorkingArea.Height}\n");
        if (!Text.Contains("WinForms") || navigation.Controls["FrameworkLabel"] is not Label edition ||
            edition.Text != "WinForms edition" || !edition.Visible)
            throw new Exception("WinForms identity label missing: " + name);
        // Render the client shell rather than the form's non-client title bar.
        shell.PerformLayout(); contentHost.PerformLayout(); footer.PerformLayout(); shell.Refresh();
        using var bitmap = new Bitmap(shell.ClientSize.Width, shell.ClientSize.Height);
        shell.DrawToBitmap(bitmap, new Rectangle(Point.Empty, shell.ClientSize));
        bitmap.Save(Path.Combine(output, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        if (signedIn || name.StartsWith("09-") || name.StartsWith("10-") || name.StartsWith("11-"))
        {
            // Visible can be true for detached controls; explicitly verify each screen.
            Button[] required = name.StartsWith("03-") ? [save] :
                name.StartsWith("04-") ? [saveModules] :
                name.StartsWith("05-") ? [activateLicence, refreshLicence] :
                name.StartsWith("09-") ? [productFeature.List.productAdd, productFeature.List.productEdit] :
                name.StartsWith("10-") || name.StartsWith("11-") ? [productFeature.Editor.productSave, productFeature.Editor.productCancel] :
                throw new InvalidOperationException("Unknown signed-in capture: " + name);
            var actual = footer.Controls.OfType<FlowLayoutPanel>().SelectMany(row => row.Controls.OfType<Button>()).ToArray();
            if (!footer.Visible || status.Parent != footer || actual.Length != required.Length ||
                required.Any(button => !actual.Contains(button) || !button.Visible))
                throw new Exception("Wrong or missing persistent actions: " + name);
            var viewport = shell.RectangleToScreen(shell.ClientRectangle);
            var area = footer.RectangleToScreen(footer.ClientRectangle);
            var bodyArea = body.RectangleToScreen(body.ClientRectangle);
            File.AppendAllText(Path.Combine(output, "layout-bounds.txt"), $"{name}: viewport={viewport}; body={bodyArea}; footer={area}\n");
            if (!viewport.Contains(area) || bodyArea.IntersectsWith(area))
                throw new Exception("Footer overlaps form body or exceeds viewport: " + name);
            foreach (var button in required)
            {
                var bounds = button.RectangleToScreen(button.ClientRectangle);
                File.AppendAllText(Path.Combine(output, "layout-bounds.txt"), $"{name}: {button.Text}; action={bounds}\n");
                if (!area.Contains(bounds) || !viewport.Contains(bounds) || bounds.Width <= 0 || bounds.Height <= 0)
                    throw new Exception("Action outside visible footer: " + name + " " + button.Text);
                var local = shell.RectangleToClient(bounds);
                int pixels = 0, matching = 0;
                for (int y = local.Top + 4; y < local.Bottom - 4; y += 3)
                    for (int x = local.Left + 4; x < local.Right - 4; x += 3)
                    {
                        var pixel = bitmap.GetPixel(x, y); pixels++;
                        if (Math.Abs(pixel.R - Teal.R) <= 8 && Math.Abs(pixel.G - Teal.G) <= 8 && Math.Abs(pixel.B - Teal.B) <= 8)
                            matching++;
                    }
                File.AppendAllText(Path.Combine(output, "layout-bounds.txt"), $"{name}: {button.Text}; rendered accent samples={matching}/{pixels}\n");
                if (pixels == 0 || matching * 5 < pixels)
                    throw new Exception("Action geometry is valid but button did not render: " + name + " " + button.Text);
            }
        }
    }


    private async void TestFlow()
    {
        try
        {
            string secret = "Test-" + Guid.NewGuid().ToString("N");
            username.Text = "developer"; developerName.Text = "Test Developer"; password.Text = secret;
            password.Clear(); CaptureScreen("01-initial-setup"); password.Text = secret;
            commission.PerformClick();
            CaptureScreen("02-login");
            AssertTab(username, password, true); AssertTab(password, username, false);
            if (AcceptButton != login) throw new Exception("Login default action missing");
            username.Clear(); password.Text = "wrong"; login.PerformClick();
            if (signedIn || invalidField != username || !status.Text.Contains("username")) throw new Exception("Required login field not highlighted");
            username.Text = "developer"; password.Text = "wrong"; login.PerformClick();
            if (signedIn) throw new Exception("Wrong login accepted");
            password.Text = secret; login.PerformClick();
            if (!signedIn || !business.Visible || !save.Visible || profile.SelectedItem is not ShopProfile) throw new Exception("Business setup controls missing after login");
            AssertTab(business, type, true); AssertTab(type, business, false);
            if (AcceptButton != save) throw new Exception("Business default action missing");
            ProcessDialogKey(Keys.Enter);
            if (invalidField != business || !status.Text.Contains("business name")) throw new Exception("Required business field not highlighted");
            business.Text = "Snack Shop"; save.PerformClick();
            if (invalidField != type || business.Text != "Snack Shop") throw new Exception("Validation lost input");
            ClearFieldError(); status.Text = "";
            business.Text = "Snack Shop"; CaptureScreen("03-business-setup");
            if (business.Text != "Snack Shop") throw new Exception("Resize lost business input");
            business.Text = "Snack Shop"; type.Text = "Counter"; owner.Text = "owner"; ownerName.Text = "Owner";
            ownerPassword.Text = secret; profile.SelectedItem = ShopProfile.BillingOnly; password.Text = secret;
            var normalSize = Size;
            Size = new Size(800, 600); PerformLayout(); FitPage();
            save.PerformClick();
            Size = normalSize; PerformLayout(); FitPage();
            if (!status.Text.Contains("saved")) throw new Exception("Setup failed");
            using var db = LocalDatabase.Open(path);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Businesses WHERE SetupComplete=0 AND InventoryEnabled=0;";
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 1) throw new Exception("Staged business missing");
            listShops.PerformClick();
            if (!status.Text.Contains("Enter the developer password")) throw new Exception("Navigation prompt missing");
            password.Text = secret; listShops.PerformClick();
            if (shops.SelectedItem is not StagedShop) throw new Exception("Business navigation failed");
            if (AcceptButton != saveModules) throw new Exception("Module default action missing");
            AssertTab(shops, switches, true);
            int discountIndex = switches.Items.IndexOf(ShopModules.Discount);
            if (discountIndex < 0) throw new Exception("Discount switch missing");
            switches.SetItemChecked(discountIndex, true);
            owner.Text = "owner"; ownerPassword.Text = secret; password.Text = secret; saveModules.PerformClick();
            if (!status.Text.Contains("Modules saved") || shops.SelectedItem is not StagedShop changed || !changed.Modules.HasFlag(ShopModules.Discount))
                throw new Exception("Module UI persistence failed");
            CaptureScreen("04-modules");
            password.Text = secret; licencePage.PerformClick();
            CaptureScreen("05-licence");
            if (!licenceStatus.Text.Contains("StateMissing")) throw new Exception("Missing licence state not shown");
            if (AcceptButton != activateLicence) throw new Exception("Licence default action missing");
            AssertTab(licenceKey, password, true); AssertTab(password, licenceKey, false);
            licenceKey.Text = "invalid"; password.Text = "wrong"; activateLicence.PerformClick();
            if (!status.Text.Contains("authentication failed") || licenceKey.Text.Length != 0)
                throw new Exception("Licence reauthentication failed");
            licenceKey.Text = "invalid"; password.Text = secret; activateLicence.PerformClick();
            if (!licenceStatus.Text.Contains("StateMissing") || !status.Text.Contains("billing remains disabled") ||
                licenceKey.Text.Length != 0 || password.Text.Length != 0 ||
                File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "licence.state")))
                throw new Exception("Unprovisioned activation accepted");
            logout.PerformClick();
            if (signedIn || password.Text.Length != 0) throw new Exception("Logout failed");
            // Synthetic second business belongs to another owner, never to this account.
            DeveloperSetup.StageBusiness(path, "developer", secret, "Other shop", "Retail", ShopProfile.FullRetail, "other", "Other", secret);
            DeveloperSetup.StageBusiness(path, "developer", secret, "Tea Shop", "Counter", ShopProfile.BillingOnly, "owner", "", secret, true);
            ownerEntry.PerformClick(); CaptureScreen("06-owner-login");
            username.Text = "developer"; password.Text = secret; ownerLogin.PerformClick();
            if (!ownerMode || ownerSession is not null || !status.Text.Contains("denied")) throw new Exception("Developer entered owner mode");
            username.Text = "owner"; password.Text = secret; ownerLogin.PerformClick();
            if (!ownerMode || signedIn || ownerBusinesses.Items.Count != 2 || password.Text.Length != 0) throw new Exception("Owner selection isolation failed");
            CaptureScreen("07-owner-selection");
            ownerSelect.PerformClick();
            if (preview is null || preview.BusinessName != "Snack Shop" || signedIn || password.Text.Length != 0 ||
                navigation.Controls.Contains(newShop)) throw new Exception("Owner preview failed");
            CaptureScreen("08-owner-dashboard");
            productFeature.NavigationButton.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 0) throw new Exception("Unexpected initial products");
            productFeature.List.productAdd.PerformClick();
            if (productFeature.Editor.productName.Parent is null || productFeature.Editor.productPrice.Parent is null || productFeature.Editor.productName.Parent == productFeature.Editor.productPrice.Parent ||
                !navigation.Controls.OfType<Label>().Any(label => label.Text.Contains("Snack Shop")))
                throw new Exception("Business SaaS-inspired product layout missing.");
            if (productFeature.Editor.productTrack.Parent is not null) throw new Exception("Inventory OFF shows tracking");
            productFeature.Editor.productSave.PerformClick(); await productFeature.PendingAction;
            if (invalidField != productFeature.Editor.productName) throw new Exception("Product name validation missing");
            productFeature.Editor.productName.Text = "Samosa"; productFeature.Editor.productPrice.Text = "10"; productFeature.Editor.productSku.Text = "SN-1"; productFeature.Editor.productBarcode.Text = "4006381333932";
            productFeature.Editor.productSave.PerformClick(); await productFeature.PendingAction;
            if (invalidField != productFeature.Editor.productBarcode) throw new Exception("Invalid barcode not highlighted");
            productFeature.Editor.productBarcode.Text = "4006381333931";
            CaptureScreen("10-product-create");
            productFeature.Editor.productSave.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 1) throw new Exception("Product create UI failed");
            CaptureScreen("09-products");
            if (feedback.LastOutcome != "success" || feedback.IsBusy || !shell.Enabled) throw new Exception("Success feedback or action restoration missing");
            productFeature.List.productAdd.PerformClick(); productFeature.Editor.productName.Text = "Duplicate"; productFeature.Editor.productPrice.Text = "11"; productFeature.Editor.productSku.Text = "SN-1";
            productFeature.Editor.productSave.PerformClick(); await productFeature.PendingAction;
            if (feedback.LastOutcome != "failure" || productFeature.Editor.productName.Text != "Duplicate" || feedback.IsBusy || !productFeature.Editor.productSave.Enabled)
                throw new Exception("Failure popup or input retention missing");
            productFeature.Editor.productCancel.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 1) throw new Exception("Duplicate product was committed");
            productFeature.List.productSearch.Text = "missing"; productFeature.List.productFind.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 0) throw new Exception("Product search failed");
            productFeature.List.productSearch.Text = "SN-1"; productFeature.List.productFind.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 1) throw new Exception("Product SKU search failed");
            productFeature.List.productSearch.Text = "04006381333931"; productFeature.List.productFind.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 1) throw new Exception("Equivalent barcode UI search failed");
            productFeature.List.productGrid.Rows[0].Selected = true; productFeature.List.productEdit.PerformClick();
            productFeature.Editor.productPrice.Text = "12.50"; CaptureScreen("11-product-price");
            productFeature.Editor.productSave.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 1 || productFeature.List.productGrid.Rows[0].Tag is not StagedProduct changedProduct || changedProduct.SellingPricePaise != 1250)
                throw new Exception("Product price UI failed");
            ownerSwitch.PerformClick();
            if (ownerBusinesses.Items.Count != 2 || password.Text.Length != 0) throw new Exception("Business switch list failed");
            ownerBusinesses.SelectedIndex = 1;
            ownerSelect.PerformClick();
            if (preview?.BusinessName != "Tea Shop" || password.Text.Length != 0) throw new Exception("Passwordless authorized switch failed");
            productFeature.NavigationButton.PerformClick(); await productFeature.PendingAction;
            if (productFeature.List.productGrid.Rows.Count != 0) throw new Exception("Other business catalogue leaked");
            var former = ownerSession;
            ownerBack.PerformClick();
            if (ownerMode || preview is not null || ownerSession is not null || ownerBusinesses.Items.Count != 0) throw new Exception("Owner logout failed");
            if (former is null || !former.IsExpired) throw new Exception("Owner session not invalidated");
            ExitCode = 0;
        }
        catch (Exception ex) { ReportTestError(ex); ExitCode = 1; }
        Close();
    }

    private void AssertTab(Control from, Control to, bool forward)
    {
        if (!from.Focus() || !SelectNextControl(from, forward, true, true, true) || !to.Focused)
            throw new Exception("Native tab traversal failed: " + from.AccessibleName + " -> " + to.AccessibleName);
    }

}
