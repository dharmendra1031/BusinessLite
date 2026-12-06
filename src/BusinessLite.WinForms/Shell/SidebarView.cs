using BusinessLite.Core.Setup;

namespace BusinessLite.WinForms;

// Sidebar rendering has no access to the database or application workspace.
internal static class SidebarView
{
    internal static void Render(FlowLayoutPanel navigation, Label workspace, int dpi,
        SetupPage page, bool developerSignedIn, bool isOwnerMode, OwnerBusinessPreview? preview,
        Button newShop, Button listShops, Button licencePage, Button logout,
        Button productsNav, Button ownerSwitch, Button ownerBack)
    {
        var kind = SetupNavigation.WorkspaceKind(developerSignedIn, isOwnerMode, preview is not null);
        navigation.Controls.Add(new Label
        {
            Text = "BusinessLite",
            ForeColor = Color.White,
            AutoSize = true,
            Font = new Font("Segoe UI", 18, FontStyle.Bold),
            Margin = new Padding(4, 0, 0, 2)
        });
        navigation.Controls.Add(new Label
        {
            Name = "FrameworkLabel",
            Text = "WinForms edition",
            AutoSize = true,
            Font = new Font("Segoe UI", 10, FontStyle.Bold),
            ForeColor = ThemePalette.Edition,
            Margin = new Padding(4, 2, 0, 8)
        });
        workspace.ForeColor = ThemePalette.Line; workspace.Text = SetupNavigation.WorkspaceLabel(developerSignedIn, isOwnerMode);
        navigation.Controls.Add(workspace);
        if (kind == SetupWorkspaceKind.Developer)
        {
            NavButton(navigation, dpi, newShop, page == SetupPage.BusinessSetup);
            NavButton(navigation, dpi, listShops, page == SetupPage.BusinessModules);
            NavButton(navigation, dpi, licencePage, page == SetupPage.Licence);
            NavButton(navigation, dpi, logout, false);
            navigation.Controls.Add(new Label
            {
                Text = "LOCAL INSTALLATION\nDevelopment build",
                AutoSize = true,
                ForeColor = ThemePalette.Line,
                Margin = new Padding(4, 26, 0, 0)
            });
        }
        else if (kind is SetupWorkspaceKind.OwnerBusiness or SetupWorkspaceKind.OwnerSelection)
        {
            if (kind == SetupWorkspaceKind.OwnerBusiness && preview is not null)
            {
                navigation.Controls.Add(new Label
                {
                    Text = preview.BusinessName + "\n" + preview.LocationName,
                    AutoSize = true,
                    MaximumSize = new Size(Scale(180, dpi), 0),
                    BackColor = ThemePalette.Identity,
                    ForeColor = Color.White,
                    Padding = new Padding(10),
                    Margin = new Padding(0, 8, 0, 12),
                    UseMnemonic = false
                });
                navigation.Controls.Add(new Label
                {
                    Text = "MASTERS",
                    AutoSize = true,
                    ForeColor = ThemePalette.Line,
                    Font = new Font("Segoe UI", 9, FontStyle.Bold),
                    Margin = new Padding(10, 6, 0, 4)
                });
                NavButton(navigation, dpi, productsNav, SetupNavigation.IsProductPage(page));
                NavButton(navigation, dpi, ownerSwitch, false);
            }
            NavButton(navigation, dpi, ownerBack, false);
        }
        else
        {
            navigation.Controls.Add(new Label
            {
                Text = "Your business.\nYour data.\nAlways local.",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 20, FontStyle.Bold),
                Margin = new Padding(4, 32, 0, 0)
            });
            navigation.Controls.Add(new Label
            {
                Text = "Private, offline Windows workspace",
                AutoSize = true,
                MaximumSize = new Size(240, 0),
                ForeColor = ThemePalette.Line,
                Margin = new Padding(4, 20, 0, 0)
            });
        }
    }

    private static int Scale(int value, int dpi) => (int)Math.Round(value * dpi / 96.0);

    private static void NavButton(FlowLayoutPanel navigation, int dpi, Button button, bool selected)
    {
        button.BackColor = selected ? ThemePalette.Selected : ThemePalette.Navy;
        button.FlatAppearance.MouseOverBackColor = ThemePalette.Selected; button.FlatAppearance.MouseDownBackColor = Color.FromArgb(41, 75, 120);
        button.ForeColor = Color.White; button.Width = Scale(182, dpi); button.Margin = new Padding(0, 3, 0, 3);
        button.TextAlign = ContentAlignment.MiddleLeft; button.Padding = new Padding(10, 0, 0, 0);
        navigation.Controls.Add(button);
    }
}
