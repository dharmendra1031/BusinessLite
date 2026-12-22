using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

internal static class SetupTests
{
    internal static void Run(string folder)
    {
        string path = Path.Combine(folder, "setup.db");
        const string developerPassword = "Dev-1234";
        const string ownerPassword = "87654321";
        try
        {
            DeveloperSetup.Commission(path, "developer", "Test Developer", "seven77");
            throw new InvalidOperationException("Seven-character developer password accepted.");
        }
        catch (ArgumentException) { Check(!File.Exists(path), "Short developer password creates no database"); }
        DeveloperSetup.Commission(path, "developer", "Test Developer", developerPassword);
        Check(DeveloperSetup.VerifyDeveloper(path, "DEVELOPER", developerPassword), "Developer valid login");
        Check(!DeveloperSetup.VerifyDeveloper(path, "developer", "wrong"), "Wrong password");
        Check(!DeveloperSetup.VerifyDeveloper(path, "unknown", developerPassword), "Unknown developer");
        Check(DeveloperSetup.VerifyDeveloper(path, "developer", developerPassword), "Valid login resets attempts");
        using var db = LocalDatabase.Open(path);
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Users WHERE AccountType='Developer'")) == 1, "One developer");
        Check(!Convert.ToString(Scalar("SELECT PasswordHash FROM Users"))!.Contains(developerPassword), "Password not plaintext");
        try { DeveloperSetup.Commission(path, "other", "Other", developerPassword); throw new Exception("Overwrite accepted"); }
        catch (IOException) { Check(true, "Commission refuses existing database"); }
        try
        {
            DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Invalid", "Retail", ShopProfile.FullRetail,
                "shortowner", "Short Owner", "seven77");
            throw new InvalidOperationException("Seven-character owner password accepted.");
        }
        catch (ArgumentException)
        {
            Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Businesses")) == 0 &&
                Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Users")) == 1, "Short owner password leaves no partial setup");
        }
        long first = DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Snacks", "Counter", ShopProfile.BillingOnly, "owner1", "Owner One", ownerPassword);
        long second = DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Retail", "Kirana", ShopProfile.FullRetail, "owner2", "Owner Two", ownerPassword);
        Check(first != second, "Independent businesses");
        using (var ownerSession = OwnerAccess.SignIn(path, "owner1", ownerPassword))
            Check(ownerSession.ListBusinesses().Count == 1, "Eight-digit owner password authenticates");
        Check(Convert.ToInt64(Scalar($"SELECT InventoryEnabled FROM Businesses WHERE Id={first}")) == 0, "Billing only inventory off");
        Check(Convert.ToInt64(Scalar($"SELECT PurchaseEnabled+InventoryEnabled+CustomerCreditEnabled+CashRegisterEnabled FROM Businesses WHERE Id={second}")) == 4, "Full retail defaults");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Locations WHERE IsDefault=1")) == 2, "Default location per business");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM BusinessUsers WHERE Role='Owner'")) == 2, "Owner memberships");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Parties WHERE Role='Owner' AND OwnerUserId IS NOT NULL;")) == 2,
            "Owner contacts created with membership");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(DISTINCT PublicId) FROM Businesses;")) == 2,
            "Distinct stable business identities");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM ReceiptProfiles")) == 2, "Receipt profiles");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM NumberSequences WHERE NextNumber=1")) == 2, "Fresh sequences");
        Check(Convert.ToInt64(Scalar("SELECT SUM(SetupComplete) FROM Businesses")) == 0 &&
              Convert.ToInt64(Scalar("SELECT SetupComplete FROM InstallationSettings")) == 0, "Not ready without licence/setup completion");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Documents")) == 0, "No fake sales");
        Check(!DeveloperSetup.VerifyDeveloper(path, "owner1", ownerPassword), "Owner cannot use Developer login");
        try { DeveloperSetup.StageBusiness(path, "owner1", ownerPassword, "Unauthorized", "Counter", ShopProfile.BillingOnly, "x", "X", ownerPassword); throw new Exception("Unauthorized setup"); }
        catch (UnauthorizedAccessException) { Check(true, "Owner cannot stage business"); }
        try { DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Duplicate", "Counter", ShopProfile.BillingOnly, "owner1", "Duplicate", ownerPassword); throw new Exception("Duplicate accepted"); }
        catch (ArgumentException ex) when (ex.ParamName == "ownerUsername") { Check(true, "Duplicate owner rejected with specific validation"); }
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Businesses")) == 2 &&
              Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Users")) == 3, "Failed setup no extra records");
        try
        {
            DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Denied shop", "Counter", ShopProfile.BillingOnly,
                "owner1", "", "wrong-owner", true);
            throw new InvalidOperationException("Wrong existing owner password accepted.");
        }
        catch (ExistingOwnerAuthorizationException)
        {
            Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Businesses")) == 2, "Existing owner denial creates no business");
        }
        long third = DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Tea Shop", "Counter", ShopProfile.BillingOnly, "owner1", "", ownerPassword, true);
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM Users")) == 3, "Existing owner not duplicated");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM BusinessUsers WHERE UserId=(SELECT Id FROM Users WHERE UsernameKey='OWNER1')")) == 2, "One owner two businesses");
        var shops = DeveloperSetup.ListStagedBusinesses(path, "developer", developerPassword);
        Check(shops.Count == 3, "Staged business list");
        var snack = shops.Single(x => x.Id == first);
        Check(snack.Modules == (ShopModules.SalesReports | ShopModules.Billing), "Read persisted module flags");
        var updated = ShopModules.Billing | ShopModules.SalesReports | ShopModules.Customer | ShopModules.CustomerCredit;
        using var workspace = new DevelopmentWorkspace(path);
        Check(workspace.SignInDeveloper("developer", developerPassword), "Workspace authenticates before module save");
        var overview = workspace.ReadDeveloperOverview(developerPassword);
        Check(!overview.InstallationComplete && overview.ActiveBusinesses == 3 && overview.IncompleteBusinesses == 3,
            "Developer overview uses stored installation and business state");
        try
        {
            workspace.ReadDeveloperOverview("wrong");
            throw new InvalidOperationException("Overview accepted incorrect developer password.");
        }
        catch (UnauthorizedAccessException) { Check(true, "Developer overview reauthenticates"); }
        var refreshed = workspace.SaveModulesAndRefresh(developerPassword, snack, updated, "owner1", ownerPassword);
        var newSnack = refreshed.Single(x => x.Id == first);
        Check(refreshed.Count == 3 && DeveloperSetup.ListStagedBusinesses(path, "developer", developerPassword)
            .Single(x => x.Id == first) == newSnack, "Atomic module refresh matches persisted revision");
        Check(newSnack.Modules == updated && newSnack.Revision == snack.Revision + 1, "Custom switches persisted");
        Check(DeveloperSetup.ListStagedBusinesses(path, "developer", developerPassword).Single(x => x.Id == third).Modules == (ShopModules.SalesReports | ShopModules.Billing), "Other shop unchanged");
        try { DeveloperSetup.SaveStagedModules(path, "developer", developerPassword, first, snack.Revision, updated, "owner1", ownerPassword); throw new Exception("Stale save"); }
        catch (InvalidOperationException) { Check(true, "Stale module revision denied"); }
        try { DeveloperSetup.SaveStagedModules(path, "developer", developerPassword, first, newSnack.Revision, ShopModules.CustomerCredit, "owner1", ownerPassword); throw new Exception("Invalid dependency"); }
        catch (ArgumentException) { Check(true, "Module dependency denied"); }
        try { DeveloperSetup.SaveStagedModules(path, "developer", developerPassword, first, newSnack.Revision, updated, "owner2", ownerPassword); throw new Exception("Wrong owner"); }
        catch (UnauthorizedAccessException) { Check(true, "Other owner denied"); }
        // Force an audit insert failure after the module UPDATE. Both must roll back.
        using (var command = db.CreateCommand())
        {
            command.CommandText = """
                CREATE TRIGGER TestRejectModuleAudit
                BEFORE INSERT ON AuditEvents
                WHEN NEW.Action='StageModules'
                BEGIN SELECT RAISE(ABORT, 'Synthetic audit failure'); END;
                """;
            command.ExecuteNonQuery();
        }

        try
        {
            workspace.SaveModulesAndRefresh(developerPassword, newSnack, ShopModules.Billing | ShopModules.SalesReports,
                "owner1", ownerPassword);
            throw new InvalidOperationException("Module update survived audit failure.");
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            Check(true, "Atomic module save rejects audit failure");
        }
        finally
        {
            using var command = db.CreateCommand();
            command.CommandText = "DROP TRIGGER TestRejectModuleAudit;";
            command.ExecuteNonQuery();
        }

        Check(workspace.ListStagedBusinesses(developerPassword).Single(x => x.Id == first) == newSnack,
            "Audit failure rolls back module flags and revision");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM AuditEvents WHERE Action='StageModules'")) == 1, "Module audit");
        string studioFolder = Path.Combine(folder, "studio");
        Directory.CreateDirectory(studioFolder);
        using (var signedOut = new DevelopmentWorkspace(path))
        {
            try
            {
                signedOut.CreateDatabaseStudioCopy(developerPassword, studioFolder);
                throw new InvalidOperationException("Signed-out copy accepted.");
            }
            catch (UnauthorizedAccessException) { Check(true, "Studio requires developer workspace"); }
        }
        try
        {
            workspace.CreateDatabaseStudioCopy("wrong", studioFolder);
            throw new InvalidOperationException("Wrong password copy accepted.");
        }
        catch (UnauthorizedAccessException) { Check(true, "Studio reauthenticates developer"); }
        Check(Directory.GetFileSystemEntries(studioFolder).Length == 0, "Denied studio creates no copy");
        string sandbox = workspace.CreateDatabaseStudioCopy(developerPassword, studioFolder);
        string secondSandbox = workspace.CreateDatabaseStudioCopy(developerPassword, studioFolder);
        Check(sandbox != secondSandbox && File.Exists(sandbox) && File.Exists(secondSandbox), "Unique studio snapshots");
        using (var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = sandbox,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString()))
        {
            snapshot.Open();
            using var edit = snapshot.CreateCommand();
            edit.CommandText = "SELECT COUNT(*) FROM Businesses;";
            Check(Convert.ToInt64(edit.ExecuteScalar()) == 3, "Studio copies committed data");
            edit.CommandText = "CREATE TABLE StudioScratch(Id INTEGER PRIMARY KEY); INSERT INTO StudioScratch VALUES(1);";
            edit.ExecuteNonQuery();
        }
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM sqlite_schema WHERE name='StudioScratch';")) == 0,
            "Studio schema edits isolated from live database");
        for (int i = 0; i < 5; i++) Check(!DeveloperSetup.VerifyDeveloper(path, "developer", "wrong"), "Failed attempt " + (i + 1));
        Check(!DeveloperSetup.VerifyDeveloper(path, "developer", developerPassword), "Temporary lockout persists");
        Check(Convert.ToInt64(Scalar("SELECT FailedAttempts FROM Users WHERE AccountType='Developer'")) == 5, "Lockout persisted in DB");
        Check(Convert.ToInt64(Scalar("SELECT COUNT(*) FROM AuditEvents WHERE Action='StageBusiness'")) == 3, "Setup audit");
        Check(Scalar("PRAGMA foreign_key_check;") is null, "Setup foreign keys");
        VerifyProfiles(folder);
        VerifyCustomModules(folder);
        VerifyDeveloperSession(folder);
        VerifySetupCompletion(folder);

        object? Scalar(string sql) { using var cmd = db.CreateCommand(); cmd.CommandText = sql; return cmd.ExecuteScalar(); }
    }

    private static void VerifyDeveloperSession(string folder)
    {
        string path = Path.Combine(folder, "developer-session.db");
        const string secret = "Dev-1234";
        const string ownerSecret = "87654321";
        DeveloperSetup.Commission(path, "developer", "Session Developer", secret);
        var clock = new DeveloperTestClock();
        using (var expiring = DeveloperSetup.Session.SignIn(path, "developer", secret, clock)
            ?? throw new InvalidOperationException("Developer timeout fixture sign-in failed."))
        using (var idleDb = LocalDatabase.Open(path))
        {
            clock.Advance(TimeSpan.FromMinutes(9));
            using (var tx = idleDb.BeginTransaction())
            {
                Check(expiring.Authorize(idleDb, tx).HasValue, "Developer activity refreshes idle timer");
                tx.Commit();
            }
            clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromTicks(1));
            Check(!expiring.IsExpired, "Developer session stays active before ten minutes");
            clock.Advance(TimeSpan.FromTicks(1));
            Check(expiring.IsExpired, "Developer session expires exactly at ten minutes");
            using var expiredTx = idleDb.BeginTransaction();
            try { expiring.Authorize(idleDb, expiredTx); throw new Exception("Idle developer still authorized"); }
            catch (DeveloperSessionExpiredException) { Check(true, "Expired developer cannot authorize an operation"); }
        }
        using var workspace = new DevelopmentWorkspace(path);
        try { workspace.ReadDeveloperOverview(); throw new Exception("Signed-out session accepted"); }
        catch (UnauthorizedAccessException) { Check(true, "Signed-out developer session denied"); }

        Check(!workspace.SignInDeveloper("developer", "wrong"), "Invalid developer login denied");
        Check(workspace.SignInDeveloper("developer", secret), "Developer signs in once");
        Check(workspace.ReadDeveloperOverview().ActiveBusinesses == 0, "Password-free overview");
        long id = workspace.StageBusiness("Session shop", "Retail", ShopProfile.BillingOnly,
            "sessionowner", "Owner", ownerSecret);
        Check(workspace.ReadDeveloperOverview().ActiveBusinesses == 1, "Password-free business creation and refresh");
        var shop = workspace.ListStagedBusinesses().Single(x => x.Id == id);
        try
        {
            workspace.SaveModulesAndRefresh(shop, shop.Modules | ShopModules.Discount, "sessionowner", "wrong");
            throw new Exception("Missing owner authorization accepted");
        }
        catch (UnauthorizedAccessException) { Check(true, "Owner approval still required"); }
        var updated = workspace.SaveModulesAndRefresh(shop, shop.Modules | ShopModules.Discount,
            "sessionowner", ownerSecret).Single(x => x.Id == id);
        Check(updated.Modules.HasFlag(ShopModules.Discount), "Password-free developer module update");
        string destination = Path.Combine(folder, "session-studio");
        Directory.CreateDirectory(destination);
        Check(File.Exists(workspace.CreateDatabaseStudioCopy(destination)), "Password-free developer snapshot");
        workspace.CheckDeveloperSession();
        using (var db = LocalDatabase.Open(path))
        using (var command = db.CreateCommand())
        {
            command.CommandText = "UPDATE Users SET SecurityRevision=SecurityRevision+1 WHERE AccountType='Developer';";
            command.ExecuteNonQuery();
        }
        try { workspace.ReadDeveloperOverview(); throw new Exception("Revoked session accepted"); }
        catch (DeveloperSessionExpiredException) { Check(workspace.DeveloperSessionExpired, "Security revision revokes developer session"); }
        workspace.Reset();
        try { workspace.ListStagedBusinesses(); throw new Exception("Logged-out session accepted"); }
        catch (UnauthorizedAccessException) { Check(true, "Logout invalidates developer session"); }
        Check(workspace.SignInDeveloper("developer", secret), "Fresh login after revocation");
        using (var db = LocalDatabase.Open(path))
        using (var command = db.CreateCommand())
        {
            command.CommandText = "UPDATE Users SET Active=0 WHERE AccountType='Developer';";
            command.ExecuteNonQuery();
        }
        try { workspace.CheckDeveloperSession(); throw new Exception("Inactive account accepted"); }
        catch (DeveloperSessionExpiredException) { Check(true, "Inactive developer cannot authorize"); }
    }

    private sealed class DeveloperTestClock : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        internal void Advance(TimeSpan interval) => timestamp += interval.Ticks;
    }

    private static void VerifySetupCompletion(string folder)
    {
        string path = Path.Combine(folder, "completion.db");
        const string developer = "Dev-1234", owner = "87654321";
        DeveloperSetup.Commission(path, "developer", "Developer", developer);
        bool valid = false;
        using var workspace = new DevelopmentWorkspace(path, () => valid);
        Check(workspace.SignInDeveloper("developer", developer), "Completion developer login");
        long first = workspace.StageBusiness("First", "Retail", ShopProfile.BillingOnly, "owner", "Owner", owner);
        long second = workspace.StageBusiness("Second", "Retail", ShopProfile.ProductOnly, "owner", "", owner, true);
        var shop = workspace.ListStagedBusinesses().Single(x => x.Id == first);
        try { workspace.CompleteBusiness(shop, "owner", owner); throw new Exception("Invalid licence completed setup"); }
        catch (InvalidOperationException) { Check(!workspace.ReadDeveloperOverview().InstallationComplete, "Invalid licence leaves setup incomplete"); }
        valid = true;
        var staleShop = shop;
        shop = workspace.SaveModulesAndRefresh(shop, shop.Modules, "owner", owner).Single(x => x.Id == first);
        Check(shop.Revision > staleShop.Revision, "Module save advances setup revision");
        try { workspace.CompleteBusiness(staleShop, "owner", owner); throw new Exception("Stale setup revision accepted"); }
        catch (InvalidOperationException)
        {
            Check(!workspace.ReadDeveloperOverview().InstallationComplete &&
                !workspace.ListStagedBusinesses().Single(x => x.Id == first).SetupComplete, "Stale setup leaves both flags incomplete");
        }
        try { workspace.CompleteBusiness(shop, "owner", "wrong"); throw new Exception("Wrong owner completed setup"); }
        catch (UnauthorizedAccessException) { Check(true, "Completion requires owner approval"); }
        using var db = LocalDatabase.Open(path);
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER RejectCompletion BEFORE INSERT ON AuditEvents
            WHEN NEW.Action='CompleteBusiness' BEGIN SELECT RAISE(ABORT,'Synthetic failure'); END;
            """;
        command.ExecuteNonQuery();
        try { workspace.CompleteBusiness(shop, "owner", owner); throw new Exception("Audit failure completed setup"); }
        catch (SqliteException)
        {
            Check(!workspace.ReadDeveloperOverview().InstallationComplete &&
                !workspace.ListStagedBusinesses().Single(x => x.Id == first).SetupComplete, "Completion rolls back both flags");
        }
        command.CommandText = "DROP TRIGGER RejectCompletion;";
        command.ExecuteNonQuery();
        var rows = workspace.CompleteBusiness(shop, "owner", owner);
        Check(rows.Count == 2 && rows.Single(x => x.Id == first).SetupComplete &&
            !rows.Single(x => x.Id == second).SetupComplete, "Completed and pending businesses remain listed independently");
        var overview = workspace.ReadDeveloperOverview();
        Check(overview.InstallationComplete && overview.IncompleteBusinesses == 1, "Installation ready with another shop pending");
        try { workspace.CompleteBusiness(shop, "owner", owner); throw new Exception("Repeated completion accepted"); }
        catch (InvalidOperationException) { Check(true, "Repeated completion rejected"); }
        using var session = OwnerAccess.SignIn(path, "owner", owner, () => valid);
        var pending = session.ListBusinesses().Single(x => x.BusinessId == second);
        long item = session.CreateStagedProduct(second, pending.LocationId, pending.SettingsRevision, new("New item", "PCS", 100));
        Check(item > 0 && session.SearchStagedProducts(second, pending.LocationId).Count == 1,
            "Second shop can prepare catalogue after first shop completes");
        Check(workspace.CompleteBusiness(rows.Single(x => x.Id == second), "owner", owner).All(x => x.SetupComplete),
            "Second shop completes independently");
        command.CommandText = "SELECT COUNT(*) FROM AuditEvents WHERE Action='CompleteBusiness';";
        Check(Convert.ToInt64(command.ExecuteScalar()) == 2, "One completion audit per shop");
    }

    private static void VerifyProfiles(string folder)
    {
        string path = Path.Combine(folder, "profiles.db");
        const string developerPassword = "Dev-1234";
        const string ownerPassword = "87654321";
        DeveloperSetup.Commission(path, "developer", "Test Developer", developerPassword);
        const ShopModules billing = ShopModules.Billing | ShopModules.SalesReports;
        const ShopModules purchase = ShopModules.Purchase | ShopModules.Supplier;
        const ShopModules full = billing | purchase | ShopModules.Inventory | ShopModules.SupplierPayables |
            ShopModules.Customer | ShopModules.CustomerCredit | ShopModules.SalesReturn | ShopModules.PurchaseReturn |
            ShopModules.CashRegister | ShopModules.Discount;
        (ShopProfile Profile, ShopModules Modules)[] expected =
        [
            (ShopProfile.BillingOnly, billing),
            (ShopProfile.BillingCredit, billing | ShopModules.Customer | ShopModules.CustomerCredit),
            (ShopProfile.BillingPurchase, billing | purchase),
            (ShopProfile.BillingInventory, billing | ShopModules.Inventory),
            (ShopProfile.FullRetail, full),
            (ShopProfile.PurchaseOnly, purchase),
            (ShopProfile.InventoryOnly, ShopModules.Inventory),
            (ShopProfile.ProductOnly, ShopModules.None),
            (ShopProfile.CustomerOnly, ShopModules.Customer),
            (ShopProfile.SupplierOnly, ShopModules.Supplier),
            (ShopProfile.CashOnly, ShopModules.CashRegister)
        ];
        Check(expected.Length == Enum.GetValues<ShopProfile>().Length, "Every business profile covered");
        foreach (var (profile, modules) in expected)
        {
            long id = DeveloperSetup.StageBusiness(path, "developer", developerPassword, profile.ToString(), "Retail",
                profile, "owner" + profile, "Owner", ownerPassword);
            var persisted = DeveloperSetup.ListStagedBusinesses(path, "developer", developerPassword).Single(x => x.Id == id);
            Check(persisted.Modules == modules && DeveloperSetup.ProfileModules(profile) == modules &&
                DeveloperSetup.ModuleDependencyError(modules) is null, "Persisted profile defaults: " + profile);
            string description = DeveloperSetup.ProfileDescription(profile);
            Check(description.StartsWith("Products, Units", StringComparison.Ordinal) &&
                description.EndsWith("; billing off", StringComparison.Ordinal) != modules.HasFlag(ShopModules.Billing),
                "Profile description matches billing setting: " + profile);
        }
    }

    private static void VerifyCustomModules(string folder)
    {
        string path = Path.Combine(folder, "custom-modules.db");
        const string developerPassword = "Dev-1234";
        const string ownerPassword = "87654321";
        DeveloperSetup.Commission(path, "developer", "Test Developer", developerPassword);
        var selected = DeveloperSetup.ChangeModuleSelection(ShopModules.None, ShopModules.SupplierPayables, true);
        Check(selected == (ShopModules.SupplierPayables | ShopModules.Supplier | ShopModules.Purchase), "Payables selects just required modules");
        selected = DeveloperSetup.ChangeModuleSelection(selected, ShopModules.Purchase, false);
        Check(selected == ShopModules.Supplier, "Removing purchase clears payables only");
        var flags = ShopModules.Billing | ShopModules.Inventory | ShopModules.CashRegister;
        long first = DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Phone shop", "Mobile Shop",
            flags, "owner", "Owner", ownerPassword);
        long second = DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Kirana", "Grocery",
            ShopModules.None, "owner", "", ownerPassword, true);
        var shops = DeveloperSetup.ListStagedBusinesses(path, "developer", developerPassword);
        Check(shops.Single(x => x.Id == first).Modules == flags && shops.Single(x => x.Id == second).Modules == ShopModules.None,
            "Exact independent flags persisted with no profile defaults or cross-shop changes");
        try
        {
            DeveloperSetup.StageBusiness(path, "developer", developerPassword, "Invalid", "Hardware",
                ShopModules.CustomerCredit, "invalid", "Invalid", ownerPassword);
            throw new InvalidOperationException("Invalid dependency was accepted.");
        }
        catch (ArgumentException) { }
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Businesses WHERE BusinessType='Mobile Shop' AND SetupComplete=0;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 1, "Shop type persisted separately without activating shop");
        cmd.CommandText = "SELECT COUNT(*) FROM Users WHERE UsernameKey='INVALID';";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0, "Invalid dependency created no owner account");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
    }
}
