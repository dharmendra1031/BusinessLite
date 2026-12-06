using BusinessLite.Core.Products;
using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;

internal static class OwnerAccessTests
{
    internal static void Run(string folder)
    {
        string path = Path.Combine(folder, "owner-access.db");
        const string dev = "Synthetic-Developer-123";
        const string pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Snacks", "Counter", ShopProfile.BillingOnly, "owner1", "Owner One", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Retail", "Kirana", ShopProfile.FullRetail, "owner1", "", pw, true);
        long c = DeveloperSetup.StageBusiness(path, "developer", dev, "Hardware", "Hardware", ShopProfile.BillingInventory, "owner2", "Owner Two", pw);
        var list = OwnerAccess.ListBusinesses(path, " OWNER1 ", pw);
        Check(list.Count == 2 && list.Select(x => x.BusinessId).ToHashSet().SetEquals(new[] { a, b }), "Owner sees exactly two authorized businesses");
        var first = list.Single(x => x.BusinessId == a);
        var second = list.Single(x => x.BusinessId == b);
        var third = OwnerAccess.ListBusinesses(path, "owner2", pw).Single();
        Check(third.BusinessId == c && third.OwnerId != first.OwnerId, "Other owner isolated");
        Check(first.OwnerId == second.OwnerId && first.LocationId != second.LocationId, "Shared owner, independent locations");
        Check(first.Modules == (ShopModules.SalesReports | ShopModules.Billing) && second.Modules.HasFlag(ShopModules.Inventory), "Owner scope module flags");
        var staged = DeveloperSetup.ListStagedBusinesses(path, "developer", dev);
        foreach (var scope in list.Append(third))
            Check(scope.Modules == staged.Single(shop => shop.Id == scope.BusinessId).Modules,
                "Owner and developer module flags agree for " + scope.BusinessName);
        Check(!first.InstallationSetupComplete && !first.BusinessSetupComplete, "Staged preview is not operational readiness");
        Check(OwnerAccess.SelectBusiness(path, "owner1", pw, b, second.LocationId) == second, "Exact scope re-read");
        Denied(() => OwnerAccess.SelectBusiness(path, "owner1", pw, c, third.LocationId), "Forged foreign business denied");
        Denied(() => OwnerAccess.SelectBusiness(path, "owner1", pw, a, second.LocationId), "Mismatched business/location denied");
        Denied(() => OwnerAccess.ListBusinesses(path, "developer", dev), "Developer cannot enter owner access");
        Denied(() => OwnerAccess.ListBusinesses(path, "owner1", "wrong"), "Wrong owner credentials denied");
        using (var workspace = new DevelopmentWorkspace(path))
        {
            Check(!workspace.DeveloperSignedIn && !workspace.OwnerMode && workspace.OwnerSession is null,
                "Workspace starts signed out");
            Check(workspace.SignInDeveloper("developer", dev) && workspace.DeveloperSignedIn,
                "Workspace verifies developer credentials");
            Check(!workspace.HasProductScope &&
                workspace.SearchProducts("").Error == ProductOperationError.AccessDenied &&
                workspace.SaveProductAsync(null, null, null).GetAwaiter().GetResult().Error == ProductOperationError.AccessDenied,
                "Developer cannot execute product operations");
            Check(!workspace.BeginOwnerLogin(), "Developer cannot silently enter owner mode");
            Check(workspace.ConfirmDeveloper(dev), "Protected operation rechecks developer credentials");
            Check(workspace.ListStagedBusinesses(dev).Count == 3, "Workspace lists staged businesses");
            Denied(() => workspace.ListStagedBusinesses("wrong"), "Workspace rejects wrong developer password");
            Check(workspace.ConfirmDeveloper(dev), "Valid password restores developer authentication");
            Denied(() => workspace.SignInOwner("owner1", pw), "Owner session requires owner entry");
            workspace.Reset();
            Check(workspace.BeginOwnerLogin(), "Workspace enters owner sign-in");
            Check(!workspace.SignInDeveloper("developer", dev), "Owner entry rejects developer transition");
            workspace.SignInOwner("owner1", pw);
            Denied(() => workspace.ListStagedBusinesses(dev), "Owner cannot list developer staging");
            Denied(() => workspace.StageBusiness(dev, "Forbidden", "Retail", ShopProfile.BillingOnly,
                "owner1", "", pw, true), "Owner cannot stage a business");
            Check(!workspace.ConfirmDeveloper(dev), "Owner cannot confirm developer access");
            Check(workspace.ListOwnerBusinesses().Count == 2, "Workspace lists authorized shops");
            Check(workspace.SelectOwnerBusiness(a, first.LocationId).BusinessId == a,
                "Workspace selects authorized shop");
            Check(workspace.HasProductScope && workspace.SearchProducts("").Succeeded &&
                workspace.SearchProductsAsync("").GetAwaiter().GetResult().Succeeded,
                "Selected owner workspace can search synchronously and asynchronously");
            Check(workspace.ListOwnerBusinesses().Count == 2 && workspace.SelectedBusiness is null,
                "Workspace switch clears old selected scope");
            Check(workspace.SelectOwnerBusiness(b, second.LocationId).BusinessId == b,
                "Workspace switches to authorized shop");
            var previousSession = workspace.OwnerSession!;
            workspace.Reset();
            Check(previousSession.IsExpired && workspace.OwnerSession is null &&
                workspace.SelectedBusiness is null && !workspace.OwnerMode && !workspace.DeveloperSignedIn,
                "Workspace logout invalidates session and scope");
            Check(!workspace.HasProductScope &&
                workspace.SearchProductsAsync("").GetAwaiter().GetResult().Error == ProductOperationError.AccessDenied,
                "Logout blocks workspace catalogue operations");
            workspace.BeginOwnerLogin();
            workspace.SignInOwner("owner1", pw);
            Denied(() => workspace.SelectOwnerBusiness(c, third.LocationId), "Workspace denies foreign business");
            Check(workspace.SelectedBusiness is null, "Denied scope is not retained");
        }
        using (var workspace = new DevelopmentWorkspace(path))
        {
            workspace.BeginOwnerLogin();
            workspace.SignInOwner("owner1", pw);
            workspace.SelectOwnerBusiness(a, first.LocationId);
            workspace.OwnerSession!.Dispose();
            Denied(() => workspace.ListOwnerBusinesses(), "Expired workspace cannot list businesses");
            Check(workspace.SelectedBusiness is null && !workspace.HasProductScope,
                "Failed business selection refresh clears previous scope");
        }

        using var session = OwnerAccess.SignIn(path, "owner1", pw);
        Check(session.ListBusinesses().Count == 2, "Preview session lists both permitted shops");
        Check(session.SelectBusiness(a, first.LocationId).BusinessId == a &&
              session.SelectBusiness(b, second.LocationId).BusinessId == b, "Preview session switches scopes without password");
        using (var forged = OwnerAccess.SignIn(path, "owner1", pw))
        {
            Denied(() => forged.SelectBusiness(c, third.LocationId), "Session forged business denied");
            Check(forged.IsExpired, "Denied selection closes session");
        }
        using (var loggedOut = OwnerAccess.SignIn(path, "owner1", pw))
        {
            loggedOut.Dispose();
            Denied(() => loggedOut.ListBusinesses(), "Disposed session cannot be reused");
        }
        using var db = LocalDatabase.Open(path);
        Denied(() => OwnerAccess.ListBusinesses(path, "owner1", "wrong"), "Owner failed login after session creation");
        Check(Scalar($"SELECT FailedAttempts FROM Users WHERE Id={first.OwnerId}") == 1, "Owner failed attempt persisted");
        OwnerAccess.ListBusinesses(path, "owner1", pw);
        Check(Scalar($"SELECT FailedAttempts FROM Users WHERE Id={first.OwnerId}") == 0, "Owner valid authentication resets attempts");
        Execute($"UPDATE Businesses SET SettingsRevision=SettingsRevision+1 WHERE Id={a};");
        Check(OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId).SettingsRevision == first.SettingsRevision + 1, "Scope reflects current settings revision");
        Check(session.SelectBusiness(a, first.LocationId).SettingsRevision == first.SettingsRevision + 1, "Session reads current settings revision");
        Execute($"UPDATE Users SET SecurityRevision=SecurityRevision+1 WHERE Id={first.OwnerId};");
        Check(OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId).SecurityRevision == first.SecurityRevision + 1, "Scope reflects current security revision");
        Denied(() => session.ListBusinesses(), "Security revision invalidates preview session");
        using var revoked = OwnerAccess.SignIn(path, "owner1", pw);
        Execute($"UPDATE BusinessUsers SET Role='Cashier' WHERE BusinessId={a} AND UserId={first.OwnerId};");
        Denied(() => OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId), "Cashier membership cannot grant owner access");
        Denied(() => revoked.SelectBusiness(a, first.LocationId), "Session rechecks role and membership");
        Execute($"UPDATE BusinessUsers SET Role='Owner',Active=0 WHERE BusinessId={a} AND UserId={first.OwnerId};");
        Denied(() => OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId), "Inactive owner membership denied");
        Execute($"UPDATE BusinessUsers SET Active=1,AllLocations=0 WHERE BusinessId={a} AND UserId={first.OwnerId};");
        Denied(() => OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId), "Missing location grant denied");
        Execute($"INSERT INTO UserLocations(BusinessId,UserId,LocationId) VALUES({a},{first.OwnerId},{first.LocationId});");
        Check(OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId).BusinessId == a, "Explicit authorized location grant accepted");
        Execute($"UPDATE Locations SET Active=0 WHERE Id={first.LocationId};");
        Denied(() => OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId), "Inactive location denied");
        Execute($"UPDATE Locations SET Active=1 WHERE Id={first.LocationId}; UPDATE Businesses SET Active=0 WHERE Id={a};");
        Denied(() => OwnerAccess.SelectBusiness(path, "owner1", pw, a, first.LocationId), "Inactive business denied");
        Execute($"UPDATE Businesses SET Active=1 WHERE Id={a}; UPDATE Users SET Active=0 WHERE Id={first.OwnerId};");
        Denied(() => OwnerAccess.ListBusinesses(path, "owner1", pw), "Inactive account denied");
        Execute($"UPDATE Users SET Active=1 WHERE Id={first.OwnerId};");
        for (int j = 0; j < 5; j++) Denied(() => OwnerAccess.ListBusinesses(path, "owner1", "wrong"), $"Owner failed login {j + 1}");
        Denied(() => OwnerAccess.ListBusinesses(path, "owner1", pw), "Owner lockout persists");
        Check(Scalar($"SELECT FailedAttempts FROM Users WHERE Id={first.OwnerId}") == 5, "Owner lockout count");
        Check(Scalar("SELECT COUNT(*) FROM Documents;") == 0 && Scalar("SELECT COUNT(*) FROM Payments;") == 0 &&
            Scalar("SELECT SUM(SetupComplete) FROM Businesses;") == 0, "Owner preview never posts or completes setup");
        void Execute(string sql) { using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Scalar(string sql) { using var cmd = db.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
    }

    private static void Denied(Action action, string name)
    {
        try { action(); }
        catch (UnauthorizedAccessException) { Check(true, name); return; }
        throw new Exception("FAIL " + name);
    }
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
    }
}
