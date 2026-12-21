using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Licensing;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Parties;
using BusinessLite.Core.Setup;
using Dharmu.Security.Core.Licensing;
#if BUSINESSLITE_ISSUER_CONTRACT
using Dharmu.Security.LicenseTool;
#endif
using Dharmu.Security.Windows.Machine;
using Dharmu.Security.Windows.Secrets;

if (!args.SequenceEqual(new[] { "--disposable-windows-runner" }) ||
    Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
    throw new InvalidOperationException("Only run on disposable Windows CI; machine key provisioning is intentional.");

var provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;
if (CngKey.Exists(WindowsMachineIdentityProvider.DeviceKeyName, provider, CngKeyOpenOptions.MachineKey))
    throw new InvalidOperationException("Expected a fresh disposable runner.");
using (var key = CngKey.Create(CngAlgorithm.ECDsaP256, WindowsMachineIdentityProvider.DeviceKeyName,
    new CngKeyCreationParameters
    {
        Provider = provider,
        KeyCreationOptions = CngKeyCreationOptions.MachineKey,
        ExportPolicy = CngExportPolicies.None,
        KeyUsage = CngKeyUsages.Signing
    })) { }
DpapiSecretProtector.Provision();
var device = new WindowsMachineIdentityProvider();
var protector = new DpapiSecretProtector();
using var issuer = ECDsa.Create(ECCurve.NamedCurves.nistP256); // ephemeral test only
var keys = new Dictionary<string, string> { ["test"] = issuer.ExportSubjectPublicKeyInfoPem() };
string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-LicenceTest-" + Guid.NewGuid());
Directory.CreateDirectory(folder);
try
{
    // Real HKLM marker and SDK keys on the disposable Windows runner.
    string testRegistry = @"SOFTWARE\BusinessLite\CI\" + Guid.NewGuid().ToString("N");
    string provisionFolder = Path.Combine(folder, "fresh");
    using (var registry = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine,
        Microsoft.Win32.RegistryView.Registry64))
    {
        try
        {
            FreshInstallationProvisioner.ProvisionFresh(provisionFolder, testRegistry);
            var fresh = new OfflineLicense(Path.Combine(provisionFolder, "licence.state"));
            Check(fresh.Check().Status == "NotActivated", "Authorized fresh provisioning initializes protected state");
            using (var marker = registry.OpenSubKey(testRegistry))
                Check(marker is not null, "Machine-wide provisioning marker exists");
            Directory.Delete(provisionFolder, true);
            try
            {
                FreshInstallationProvisioner.ProvisionFresh(provisionFolder, testRegistry);
                throw new Exception("Deleted directory was provisioned again");
            }
            catch (InvalidOperationException) { Check(true, "Machine marker prevents deleted-directory reinitialization"); }
            Check(!Directory.Exists(provisionFolder), "Denied provisioning leaves missing directory unchanged");
            string existingFolder = Path.Combine(folder, "existing");
            Directory.CreateDirectory(existingFolder);
            File.WriteAllText(Path.Combine(existingFolder, "BusinessLite.db"), "existing fixture");
            try
            {
                FreshInstallationProvisioner.ProvisionFresh(existingFolder, testRegistry + "-existing");
                throw new Exception("Existing database was provisioned again");
            }
            catch (InvalidOperationException) { Check(true, "Existing installation is not fresh"); }
            Check(File.ReadAllText(Path.Combine(existingFolder, "BusinessLite.db")) == "existing fixture",
                "Existing database remains untouched");
        }
        finally { registry.DeleteSubKeyTree(testRegistry, throwOnMissingSubKey: false); }
    }
    string path = Path.Combine(folder, "licence.state");
    var runtime = new OfflineLicense(path, device, protector, keys);
    DateTime start = new(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);
    string machine = runtime.ComputerId;
    var requestEnvelope = JsonSerializer.Deserialize<ActivationRequestEnvelope>(runtime.CreateActivationRequest(),
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    byte[] requestPayload = Convert.FromBase64String(requestEnvelope.Payload);
    byte[] requestPublic = Convert.FromBase64String(requestEnvelope.DevicePublicKey);
    var request = JsonSerializer.Deserialize<ActivationRequest>(requestPayload, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    using (var verifier = ECDsa.Create())
    {
        verifier.ImportSubjectPublicKeyInfo(requestPublic, out int read);
        Check(read == requestPublic.Length && verifier.VerifyData(requestPayload,
            Convert.FromBase64String(requestEnvelope.Signature), HashAlgorithmName.SHA256), "Exported activation request device signature valid");
    }
    Check(request.SchemaVersion == 2 && request.ProductCode == "BusinessLite" && request.MachineCode == machine &&
        machine == Convert.ToHexString(SHA256.HashData(requestPublic)) && request.CreatedAtUtc.Kind == DateTimeKind.Utc,
        "Activation request matches actual device and product");
    Check(!File.Exists(path) && !File.Exists(path + ".initialized"), "Request export does not initialize licence state");
    var signed = Sign(1, 1, machine, start.AddHours(2));
    Check(runtime.Evaluate(signed, start).Status == "StateMissing", "Missing state cannot activate");
    runtime.InitializeNewState(start);
    Check(runtime.Evaluate(null, start).Status == "NotActivated", "New state not activated");
    Check(runtime.Evaluate(Sign(1, 1, "OTHER-PC", start.AddHours(2)), start).Status == "MachineMismatch", "Signed other machine denied");
    Check(runtime.Evaluate(Sign(1, 1, machine, start.AddHours(2), product: "BusinessLite-DEMO"), start).Status == "ProductMismatch", "Public generator demo product denied");
    Check(runtime.Evaluate(Sign(1, 1, machine, null), start).Status == "FixedExpiryRequired", "Lifetime denied");
    var envelope = JsonSerializer.Deserialize<LicenseEnvelope>(signed, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    byte[] signature = Convert.FromBase64String(envelope.Signature);
    signature[0] ^= 1;
    var tampered = JsonSerializer.Serialize(new LicenseEnvelope { Algorithm = envelope.Algorithm, KeyId = envelope.KeyId, Payload = envelope.Payload, Signature = Convert.ToBase64String(signature) }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    Check(runtime.Evaluate(tampered, start).Status == "InvalidSignature", "Tampered signature denied");
    string signedPath = Path.Combine(folder, "signed.lic");
    File.WriteAllText(signedPath, signed);
    Check(OfflineLicense.ReadSignedLicenceFile(signedPath) == signed, "Signed file imports the exact envelope");
    File.WriteAllText(signedPath, "  " + signed + "\r\n", new System.Text.UTF8Encoding(true));
    Check(OfflineLicense.ReadSignedLicenceFile(signedPath) == signed, "UTF-8 BOM and outer whitespace accepted");
    string invalidPath = Path.Combine(folder, "invalid.lic");
    foreach (string invalid in new[] { "", "   ", new string('x', 65537) })
    {
        File.WriteAllText(invalidPath, invalid);
        try { _ = OfflineLicense.ReadSignedLicenceFile(invalidPath); throw new Exception("Invalid file accepted"); }
        catch (InvalidDataException) { Check(true, "Empty or oversized licence file rejected"); }
    }
    Check(runtime.Evaluate(OfflineLicense.ReadSignedLicenceFile(signedPath), start).IsValid, "Fixed-date licence activated from file");
    var restarted = new OfflineLicense(path, device, protector, keys);
    Check(restarted.Evaluate(null, start.AddMinutes(5)).IsValid, "Persisted state restart");
    Check(restarted.Evaluate(null, start).Status == "ClockRollback", "Backwards clock denied");
    Check(restarted.Evaluate(null, start.AddHours(2)).Status == "Expired", "Exact expiry denied");
    Check(new OfflineLicense(path, device, protector, keys).Evaluate(null, start.AddHours(1)).Status == "ClockRollback", "Expiry rollback denied after restart");
    string renewal = Sign(1, 2, machine, start.AddHours(4));
    Check(restarted.Evaluate(renewal, start.AddHours(2)).IsValid, "Signed renewal");
    Check(restarted.Evaluate(signed, start.AddHours(2)).Status == "Expired", "Expired old licence denied");
    Check(restarted.Evaluate(Sign(1, 1, machine, start.AddHours(8)), start.AddHours(2)).Status == "StaleLicence", "Stale signed revision denied");
    Check(restarted.Evaluate(Sign(99, 1, machine, start.AddHours(8)), start.AddHours(2)).Status == "StaleLicence", "Unrelated licence replacement denied");
    Check(!new OfflineLicense(path).Evaluate(null, start.AddHours(2)).IsValid, "No approved production key fails closed");
    Check(restarted.Evaluate(Sign(99, 3, machine, start.AddHours(8), revoked: true), start.AddHours(2)).Status == "StaleLicence",
        "Unrelated revocation denied");
    Check(restarted.Evaluate(Sign(1, 1, machine, start.AddHours(8), revoked: true), start.AddHours(2)).Status == "StaleLicence",
        "Stale revocation denied");
    string revocation = Sign(1, 3, machine, start.AddHours(4), revoked: true);
    Check(restarted.Evaluate(revocation, start.AddHours(2)).Status == "Revoked", "Signed revocation recorded");
    var revokedRuntime = new OfflineLicense(path, device, protector, keys);
    Check(revokedRuntime.Evaluate(null, start.AddHours(2)).Status == "Revoked", "Revocation persists after restart");
    Check(revokedRuntime.Evaluate(Sign(1, 4, machine, start.AddHours(8)), start.AddHours(2)).Status == "StaleLicence",
        "Revoked licence cannot renew under same identity");
    Check(revokedRuntime.Evaluate(revocation, start.AddHours(2)).Status == "Revoked", "Revocation replay is idempotent");
    string original = File.ReadAllText(path);
    File.WriteAllText(path, "invalid ciphertext");
    Check(!restarted.Evaluate(null, start.AddHours(2)).IsValid, "Tampered state denied");
    File.WriteAllText(path, original);
    File.Delete(path);
    Check(restarted.Evaluate(renewal, start.AddHours(2)).Status == "StateMissing", "State deletion cannot reactivate");
    try { restarted.InitializeNewState(start); throw new Exception("Reinitialization accepted"); }
    catch (InvalidOperationException) { Check(true, "Initialized marker prevents reset"); }
    // Exercise the actual desktop Core boundary with signed test licences, not a Boolean licence stub.
    start = DateTime.UtcNow;
    string livePath = Path.Combine(folder, "business.licence.state");
    string databasePath = Path.Combine(folder, "BusinessLite.db");
    var liveLicence = new OfflineLicense(livePath, device, protector, keys);
#if BUSINESSLITE_ISSUER_CONTRACT
    // Same pinned issuer/parser used by Licence-genrator; no production key or customer data.
    var ownerIssuer = new LicenseIssuer(Path.Combine(folder, "issuer-ledger"), issuer, "test", keys);
    long issuedLicenceId;
#endif
    const string developerPassword = "Synthetic-Dev-123";
    const string ownerPassword = "Synthetic-Owner-123";
    using (var workspace = new DevelopmentWorkspace(databasePath, () => liveLicence.Check().IsValid))
    {
        workspace.Commission("developer", "Developer", developerPassword);
        Check(workspace.SignInDeveloper("developer", developerPassword), "Fresh developer login");
        long first = workspace.StageBusiness("Snack shop", "Retail", ShopProfile.BillingOnly,
            "owner", "Owner", ownerPassword);
        var shop = workspace.ListStagedBusinesses().Single();
        try
        {
            workspace.CompleteBusiness(shop, "owner", ownerPassword);
            throw new Exception("Unlicensed setup completed");
        }
        catch (InvalidOperationException)
        {
            Check(!workspace.ReadDeveloperOverview().InstallationComplete, "Missing licence blocks completion");
        }
        liveLicence.InitializeNewState(start);
#if BUSINESSLITE_ISSUER_CONTRACT
        string exportedRequest = liveLicence.CreateActivationRequest();
        string issuedFile = ownerIssuer.Issue(exportedRequest, "BusinessLite", 1, 1, 1, DateTime.UtcNow);
        issuedLicenceId = ownerIssuer.List().Single().LicenseId;
        Check(liveLicence.Activate(OfflineLicense.ReadSignedLicenceFile(issuedFile)).IsValid,
            "Pinned issuer accepts Windows request and activates fresh BusinessLite installation");
#else
        Check(liveLicence.Activate(Sign(2, 1, machine, start.AddHours(4))).IsValid,
            "Actual signed licence activates fresh installation");
#endif
        Check(workspace.CompleteBusiness(shop, "owner", ownerPassword).Single().SetupComplete,
            "Valid signed licence permits first business completion");
        long second = workspace.StageBusiness("Second shop", "Retail", ShopProfile.BillingCredit,
            "owner", "", ownerPassword, true);
        Check(workspace.ListStagedBusinesses().Count == 2 && first != second,
            "Second business can be created after installation completion");
        var creditShop = workspace.ListStagedBusinesses().Single(x => x.Id == second);
        workspace.SaveModulesAndRefresh(creditShop, creditShop.Modules | ShopModules.CashRegister | ShopModules.SalesReturn | ShopModules.SalesReports | ShopModules.Purchase | ShopModules.Inventory, "owner", ownerPassword);
        Check(workspace.CompleteBusiness(workspace.ListStagedBusinesses().Single(x => x.Id == second),
            "owner", ownerPassword).All(x => x.SetupComplete), "One signed licence covers both businesses");
    }
    using (var workspace = new DevelopmentWorkspace(databasePath, () => liveLicence.Check().IsValid))
    {
        Check(workspace.BeginOwnerLogin(), "Owner login available after completion");
        workspace.SignInOwner("owner", ownerPassword);
        var businesses = workspace.ListOwnerBusinesses();
        Check(businesses.Count == 2 && businesses.All(x => x.BusinessSetupComplete),
            "Owner can select both completed shops");
        var billingShop = businesses.Single(x => !x.Modules.HasFlag(ShopModules.CustomerCredit));
        var scope = workspace.SelectOwnerBusiness(billingShop.BusinessId, billingShop.LocationId);
        var session = workspace.OwnerSession!;
        long product = session.CreateStagedProduct(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
            new("Tea", "CUP", 1000));
        var item = session.ReadPosPreviewProduct(scope.BusinessId, scope.LocationId, product);
        var cart = new PosPreviewCart();
        cart.Add(item.Select(item.Units.Single().Id), 2);
        var outcome = session.PostOperationalSale(scope, cart.Lines, 2000, 2000, 0, 2000, false);
        Check(outcome.Receipt is { Number: 1, TotalPaise: 2000 }, "Signed licence permits actual invoice posting");
        session.AcknowledgePendingSale(scope, outcome);
        var orders = session.ReadOrderRegister(scope, long.MaxValue, "S-1", "Paid");
        Check(orders.Count == 1 && orders.Total == 2000 && orders.Received == 2000 && orders.Balance == 0 &&
            orders.Rows.Single().PaymentStatus == "Paid", "Order register search and original settlement");
        Check(session.ReadOrderRegister(scope, long.MaxValue, "", "Unpaid").Count == 0 &&
            session.ReadOrderRegister(scope, long.MaxValue, "not-found", "All").Rows.Count == 0,
            "Order register filters exclude nonmatches");
        var orderDay = DateOnly.ParseExact(orders.Rows.Single().Date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Check(session.ReadOrderRegister(scope, long.MaxValue, "", "All", orderDay, orderDay).Count == 1,
            "Order register includes both business date boundaries");
        Check(session.ReadOrderRegister(scope, long.MaxValue, "", "All", orderDay.AddDays(1)).Count == 0 &&
            session.ReadOrderRegister(scope, long.MaxValue, "", "All", null, orderDay.AddDays(-1)).Count == 0,
            "Order register excludes dates outside range");
        try
        {
            session.ReadOrderRegister(scope, long.MaxValue, "", "All", orderDay.AddDays(1), orderDay);
            throw new Exception("Reversed order date range accepted");
        }
        catch (ArgumentException) { Check(true, "Reversed date range rejected"); }
        Check(session.ReadOrderRegister(scope, orders.Rows.Single().Id, "", "Paid").Rows.Count == 0,
            "Order register cursor excludes already displayed invoice");
        var other = businesses.Single(x => x.BusinessId != scope.BusinessId);
        var otherScope = workspace.SelectOwnerBusiness(other.BusinessId, other.LocationId);
        Check(workspace.OwnerSession!.ReadOrderRegister(otherScope, long.MaxValue, "", "All").Count == 0,
            "Order register isolates businesses");
        var creditSession = workspace.OwnerSession!;
        long creditProduct = creditSession.CreateStagedProduct(otherScope.BusinessId, otherScope.LocationId, otherScope.SettingsRevision,
            new("Credit tea", "CUP", 1000));
        long party = creditSession.CreateStagedParty(otherScope.BusinessId, otherScope.LocationId, otherScope.SettingsRevision,
            new("Synthetic customer", PartyTradingRole.Customer));
        var contact = creditSession.SearchStagedParties(otherScope.BusinessId, otherScope.LocationId, "Synthetic customer").Single();
        creditSession.SetStagedCreditLimit(otherScope.BusinessId, otherScope.LocationId, otherScope.SettingsRevision,
            party, contact.Revision, 10000, "Synthetic collection test");
        var creditCart = new PosPreviewCart();
        var creditItem = creditSession.ReadPosPreviewProduct(otherScope.BusinessId, otherScope.LocationId, creditProduct);
        creditCart.Add(creditItem.Select(creditItem.Units.Single().Id), 2);
        Check(creditSession.ReadCashRegister(otherScope) is null, "No implicit cash session");
        var drawer = creditSession.OpenCashRegister(otherScope, 1000);
        try
        {
            creditSession.OpenCashRegister(otherScope, 2000);
            throw new Exception("Duplicate cash session accepted");
        }
        catch (InvalidOperationException) { Check(true, "Duplicate opening denied"); }
        var creditSale = creditSession.PostOperationalSale(otherScope, creditCart.Lines, 2000, 500, 0, 500, false,
            party, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)));
        creditSession.AcknowledgePendingSale(otherScope, creditSale);
        long doc = creditSale.Receipt!.Id;
        var initial = creditSession.ReadOrderCollection(otherScope, doc);
        Check(initial.Balance == 1500, "Original credit outstanding");
        string collectionKey = Guid.NewGuid().ToString("N");
        var receipt = creditSession.CollectOrderPayment(otherScope, party, doc, collectionKey, 1000, 1500, "Cash", false);
        Check(creditSession.CollectOrderPayment(otherScope, party, doc, collectionKey, 1000, 1500, "Cash", false) == receipt,
            "Identical collection replay returns original payment");
        Check(creditSession.ReadOrderRegister(otherScope, long.MaxValue, "", "Partial").Balance == 500,
            "Live register reflects partial collection");
        try
        {
            creditSession.CollectOrderPayment(otherScope, party, doc, Guid.NewGuid().ToString("N"), 500, 1500, "Cash", false);
            throw new Exception("Stale collection accepted");
        }
        catch (InvalidOperationException) { Check(true, "Stale outstanding denied"); }
        creditSession.CollectOrderPayment(otherScope, party, doc, Guid.NewGuid().ToString("N"), 500, 500, "UPI", true);
        Check(creditSession.ReadOrderRegister(otherScope, long.MaxValue, "", "Paid").Balance == 0,
            "Full collection changes register to paid");
        var history = creditSession.ReadOrderPaymentHistory(otherScope, doc);
        Check(history.Total == 2000 && history.Received == 2000 && history.Outstanding == 0 && history.PaymentStatus == "Paid",
            "Order details show live settled balance");
        Check(history.Entries.Count == 3 && history.Entries[0].Purpose == "Sale" &&
            history.Entries[1].Purpose == "Collection" && history.Entries[1].Amount == 1000 &&
            history.Entries[2].Method == "UPI" && history.Entries[2].Amount == 500,
            "History includes each collection without duplicate replay");
        Check(creditSession.ReadPostedInvoice(otherScope, doc).Outstanding == 1500, "Original receipt remains unchanged");
        long correction = creditSession.ReverseOrderCollection(otherScope, doc, receipt.PaymentId, 0, "Synthetic collection correction");
        var corrected = creditSession.ReadOrderPaymentHistory(otherScope, doc);
        Check(corrected.Outstanding == 1000 && corrected.Received == 1000 &&
            corrected.Entries.Single(x => x.Id == receipt.PaymentId).Reversed &&
            corrected.Entries.Single(x => x.Id == correction).Amount == -1000,
            "Collection reversal restores outstanding without erasing history");
        Check(creditSession.ReadOrderRegister(otherScope, long.MaxValue, "", "Partial").Balance == 1000 &&
            creditSession.ReadOrderCollection(otherScope, doc).Balance == 1000 &&
            creditSession.ReadCashRegister(otherScope)!.Expected == 1500,
            "Register, customer ledger and drawer reconcile after correction");
        try
        {
            creditSession.ReverseOrderCollection(otherScope, doc, receipt.PaymentId, 1000, "Duplicate correction");
            throw new Exception("Repeated reversal accepted");
        }
        catch (InvalidOperationException) { Check(true, "Repeated reversal denied"); }
        try
        {
            creditSession.ReverseOrderCollection(otherScope, doc, history.Entries[0].Id, 1000, "Original billing correction");
            throw new Exception("Original billing reversal accepted");
        }
        catch (InvalidOperationException) { Check(true, "Original billing cannot be reversed here"); }
        creditSession.CollectOrderPayment(otherScope, party, doc, Guid.NewGuid().ToString("N"), 1000, 1000, "Cash", false);
        Check(creditSession.ReadOrderPaymentHistory(otherScope, doc).Outstanding == 0, "Recollection after reversal settles invoice");
        var liveDrawer = creditSession.ReadCashRegister(otherScope)!;
        Check(liveDrawer.Expected == 2500 && liveDrawer.CashIn == 2500 && liveDrawer.CashOut == 1000,
            "Cash sale and collection counted once; UPI excluded");
        try
        {
            creditSession.CloseCashRegister(otherScope, drawer.Id, 1000, 2400);
            throw new Exception("Stale closing accepted");
        }
        catch (InvalidOperationException) { Check(true, "Stale cash closing denied"); }
        string moveKey = Guid.NewGuid().ToString("N");
        var deposited = creditSession.MoveCash(otherScope, drawer.Id, 2500, moveKey, 500, true, "Owner deposit");
        Check(deposited.Expected == 3000, "Manual cash in adds to drawer");
        Check(creditSession.MoveCash(otherScope, drawer.Id, 2500, moveKey, 500, true, "Owner deposit").Expected == 3000,
            "Manual cash movement replay counted once");
        try
        {
            creditSession.MoveCash(otherScope, drawer.Id, 3000, Guid.NewGuid().ToString("N"), 3001, false, "Excess withdrawal");
            throw new Exception("Excess cash out accepted");
        }
        catch (InvalidOperationException) { Check(true, "Excess cash out denied"); }
        try
        {
            creditSession.MoveCash(otherScope, drawer.Id, 2500, Guid.NewGuid().ToString("N"), 500, false, "Stale withdrawal");
            throw new Exception("Stale cash movement accepted");
        }
        catch (InvalidOperationException) { Check(true, "Stale manual movement denied"); }
        var withdrawn = creditSession.MoveCash(otherScope, drawer.Id, 3000, Guid.NewGuid().ToString("N"), 500, false, "Owner withdrawal");
        Check(withdrawn.Expected == 2500, "Manual cash out reduces drawer");
        var closed = creditSession.CloseCashRegister(otherScope, drawer.Id, 2500, 2400);
        Check(!closed.IsOpen && closed.Difference == -100 && creditSession.ReadCashRegister(otherScope) == closed,
            "Closing stores expected, counted and shortage");
        try
        {
            creditSession.PostOperationalSale(otherScope, creditCart.Lines, 2000, 2000, 0, 2000, false);
            throw new Exception("Cash sale without open drawer accepted");
        }
        catch (InvalidOperationException) { Check(true, "Closed drawer blocks cash sale"); }
        var pending = creditSession.ResolvePendingSale(otherScope);
        if (pending is not null)
        {
            Check(pending.Receipt is null, "Rejected cash sale did not commit");
            creditSession.AcknowledgePendingSale(otherScope, pending);
        }
        try
        {
            creditSession.ReturnFullSale(otherScope, doc, 1500, 500, "Closed drawer return");
            throw new Exception("Cash refund with closed register accepted");
        }
        catch (InvalidOperationException) { Check(true, "Closed register blocks return and refund"); }
        Check(creditSession.ReadOrderPaymentHistory(otherScope, doc).Received == 2000, "Rejected return preserves invoice");
        creditSession.OpenCashRegister(otherScope, 2000);
        long returnId = creditSession.ReturnFullSale(otherScope, doc, 1500, 500, "Synthetic full return");
        var returned = creditSession.ReadOrderPaymentHistory(otherScope, doc);
        Check(returnId > 0 && returned.Returned && returned.Received == 0 && returned.Outstanding == 0 &&
            returned.Entries.Count(x => x.Purpose == "ReturnRefund") == 2 &&
            creditSession.ReadOrderRegister(otherScope, long.MaxValue, "", "Returned").Count == 1 &&
            creditSession.ReadOrderCollection(otherScope, doc).Balance == 0 &&
            creditSession.ReadCashRegister(otherScope)!.Expected == 500, "Full mixed refund reconciles order, ledger and cash");
        try
        {
            creditSession.ReturnFullSale(otherScope, doc, 1500, 500, "Duplicate return");
            throw new Exception("Duplicate return accepted");
        }
        catch (InvalidOperationException) { Check(true, "Duplicate full return blocked"); }
        long secondProduct = creditSession.CreateStagedProduct(otherScope.BusinessId, otherScope.LocationId, otherScope.SettingsRevision,
            new("Credit biscuits", "PCS", 1000));
        var secondItem = creditSession.ReadPosPreviewProduct(otherScope.BusinessId, otherScope.LocationId, secondProduct);
        var mixedCart = new PosPreviewCart();
        mixedCart.Add(creditItem.Select(creditItem.Units.Single().Id), 1);
        mixedCart.Add(secondItem.Select(secondItem.Units.Single().Id), 1);
        var mixedSale = creditSession.PostOperationalSale(otherScope, mixedCart.Lines, 2000, 500, 500, 500, true,
            party, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)));
        creditSession.AcknowledgePendingSale(otherScope, mixedSale);
        long mixedDoc = mixedSale.Receipt!.Id;
        creditSession.ReturnFullSale(otherScope, mixedDoc, 0, 0, "Return first item against credit", 1, 2000, 1000);
        var partial = creditSession.ReadOrderPaymentHistory(otherScope, mixedDoc);
        Check(!partial.Returned && partial.ReturnedLines.SequenceEqual(new[] { 1 }) && partial.Total == 1000 &&
            partial.Received == 1000 && partial.Outstanding == 0 &&
            creditSession.ReadOrderCollection(otherScope, mixedDoc).Balance == 0 &&
            creditSession.ReadOrderRegister(otherScope, long.MaxValue, "", "Paid").Total == 1000,
            "Partial item return adjusts debt without refund");
        try
        {
            creditSession.ReturnFullSale(otherScope, mixedDoc, 500, 500, "Already returned", 1, 1000, 1000);
            throw new Exception("Repeated item return accepted");
        }
        catch (InvalidOperationException) { Check(true, "Repeated item return denied"); }
        creditSession.ReturnFullSale(otherScope, mixedDoc, 500, 500, "Return remaining item", null, 1000, 1000);
        var fullyReturned = creditSession.ReadOrderPaymentHistory(otherScope, mixedDoc);
        Check(fullyReturned.Returned && fullyReturned.ReturnedLines.Count == 2 && fullyReturned.Received == 0 &&
            creditSession.ReadCashRegister(otherScope)!.Expected == 500 &&
            creditSession.ReadPostedInvoice(otherScope, mixedDoc).Total == 2000,
            "Remaining item return refunds mixed payments and preserves original invoice");
        var quantityCart = new PosPreviewCart();
        quantityCart.Add(secondItem.Select(secondItem.Units.Single().Id), 3);
        var quantitySale = creditSession.PostOperationalSale(otherScope, quantityCart.Lines, 3000, 0, 3000, 0, true);
        creditSession.AcknowledgePendingSale(otherScope, quantitySale);
        long quantityDoc = quantitySale.Receipt!.Id;
        var q = creditSession.ReadOrderPaymentHistory(otherScope, quantityDoc).ReturnQuantities.Single();
        creditSession.ReturnFullSale(otherScope, quantityDoc, 0, 1000, "First of three pieces", 1, 3000, 3000, q.Scale, 0);
        var firstPart = creditSession.ReadOrderPaymentHistory(otherScope, quantityDoc);
        Check(firstPart.ReturnQuantities.Single().Remaining == 2L * q.Scale && firstPart.Total == 2000 && firstPart.Received == 2000,
            "Quantity return preserves remaining pieces and payments");
        try
        {
            creditSession.ReturnFullSale(otherScope, quantityDoc, 0, 1000, "Stale quantity", 1, 2000, 2000, q.Scale, 0);
            throw new Exception("Stale return quantity accepted");
        }
        catch (InvalidOperationException) { Check(true, "Stale return quantity denied"); }
        try
        {
            creditSession.ReturnFullSale(otherScope, quantityDoc, 0, 3000, "Too many pieces", 1, 2000, 2000, 3L * q.Scale, q.Scale);
            throw new Exception("Excess return quantity accepted");
        }
        catch (ArgumentException) { Check(true, "Excess return quantity denied"); }
        creditSession.ReturnFullSale(otherScope, quantityDoc, 0, 2000, "Return remaining pieces", null, 2000, 2000);
        Check(creditSession.ReadOrderPaymentHistory(otherScope, quantityDoc).Returned &&
            creditSession.ReadPostedInvoice(otherScope, quantityDoc).Total == 3000, "Quantity return completes original invoice");
        Check(ReturnQuantityState.Portion(100, 3, 0, 1) + ReturnQuantityState.Portion(100, 3, 1, 1) +
            ReturnQuantityState.Portion(100, 3, 2, 1) == 100, "Cumulative rounding restores exact original amount");
        var higher = ExchangeSettlement.Calculate(5000, 5000, 2000, 3000);
        Check(higher.CreditToReplacement == 2000 && higher.AmountToCollect == 1000 && higher.AmountToRefund == 0,
            "Exchange quote collects only additional value");
        var lower = ExchangeSettlement.Calculate(5000, 5000, 2000, 1500);
        Check(lower.CreditToReplacement == 1500 && lower.AmountToCollect == 0 && lower.AmountToRefund == 500,
            "Exchange quote refunds only unused credit");
        var equal = ExchangeSettlement.Calculate(5000, 5000, 2000, 2000);
        Check(equal.AmountToCollect == 0 && equal.AmountToRefund == 0 && equal.CreditToReplacement == 2000,
            "Equal exchange needs no payment");
        var creditExchange = ExchangeSettlement.Calculate(5000, 3000, 3000, 2500);
        Check(creditExchange.OriginalDebtAdjustment == 2000 && creditExchange.CreditToReplacement == 1000 &&
            creditExchange.AmountToCollect == 1500, "Exchange quote settles old debt before transferring credit");

        // Disposable integration fixture: prove the two existing writers can
        // participate in one transaction without either committing independently.
        // These test-only UPI rows are rolled back, not a production exchange.
        string provisionalKey = Guid.NewGuid().ToString("N");
        using (var exchangeDb = LocalDatabase.Open(databasePath))
        using (var exchangeTx = exchangeDb.BeginTransaction(deferred: false))
        {
            var provisional = SaleWriter.PostInTransaction(exchangeDb, exchangeTx, otherScope, provisionalKey,
                quantityCart.Lines, 3000, 0, 3000, 0, true);
            OwnerPreviewSession.ReturnSaleInTransaction(exchangeDb, exchangeTx, otherScope, provisional.Id, 0, 3000,
                "Transaction rollback test");
            using var verify = exchangeDb.CreateCommand();
            verify.Transaction = exchangeTx;
            verify.CommandText = "SELECT COUNT(*) FROM Documents WHERE BusinessId=$b AND State='Posted' AND (RequestKey=$key OR RequestKey=$return);";
            verify.Parameters.AddWithValue("$b", otherScope.BusinessId);
            verify.Parameters.AddWithValue("$key", provisionalKey);
            verify.Parameters.AddWithValue("$return", "full-return:" + provisional.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Check(Convert.ToInt64(verify.ExecuteScalar()) == 2, "Both writers share one uncommitted transaction");
            exchangeTx.Rollback();
        }
        using (var exchangeDb = LocalDatabase.Open(databasePath))
        using (var verify = exchangeDb.CreateCommand())
        {
            verify.CommandText = "SELECT COUNT(*) FROM Documents WHERE BusinessId=$b AND RequestKey=$key;";
            verify.Parameters.AddWithValue("$b", otherScope.BusinessId);
            verify.Parameters.AddWithValue("$key", provisionalKey);
            Check(Convert.ToInt64(verify.ExecuteScalar()) == 0, "Shared transaction rollback removes provisional sale and return");
        }
        var exchangeCart = new PosPreviewCart();
        exchangeCart.Add(secondItem.Select(secondItem.Units.Single().Id), 2);
        var originalExchange = creditSession.PostOperationalSale(otherScope, exchangeCart.Lines, 2000, 0, 2000, 0, true);
        creditSession.AcknowledgePendingSale(otherScope, originalExchange);
        long originalId = originalExchange.Receipt!.Id;
        var replacementCart = new PosPreviewCart();
        replacementCart.Add(creditItem.Select(creditItem.Units.Single().Id), 3);
        long drawerBefore = creditSession.ReadCashRegister(otherScope)!.Expected;
        string exchangeKey = Guid.NewGuid().ToString("N");
        var exchange = creditSession.PostOperationalExchange(otherScope, exchangeKey, originalId, null, null, null,
            2000, 2000, replacementCart.Lines, 3000, 1000, 0, false, "Synthetic exchange");
        Check(exchange.Settlement.CreditToReplacement == 2000 && exchange.Settlement.AmountToCollect == 1000 &&
            creditSession.ReadOrderPaymentHistory(otherScope, originalId).Returned &&
            creditSession.ReadOrderPaymentHistory(otherScope, exchange.Replacement.Id).Outstanding == 0 &&
            creditSession.ReadPostedInvoice(otherScope, exchange.Replacement.Id).ExchangeCreditPaise == 2000 &&
            creditSession.ReadCashRegister(otherScope)!.Expected == drawerBefore + 1000,
            "Exchange transfers non-cash credit and posts only real difference");
        var exchangePending = creditSession.ResolvePendingSale(otherScope);
        Check(exchangePending is not null && exchangePending.Key == exchangeKey && exchangePending.Receipt == exchange.Replacement,
            "Exchange replacement is recoverable through the checkout marker");
        creditSession.AcknowledgePendingSale(otherScope, exchangePending!);
        Check(creditSession.ReadOrderRegister(otherScope, long.MaxValue, "", "Paid").Total == 3000,
            "Exchange register reconciles replacement invoice");
        DateOnly reportDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var dailyReport = creditSession.ReadEssentialSalesReport(otherScope, reportDate.AddDays(-1), reportDate.AddDays(1));
        Check(dailyReport.Days.Sum(x => x.Sales) == 12000 && dailyReport.Days.Sum(x => x.Returns) == 9000 &&
            dailyReport.Days.Sum(x => x.NetSales) == 3000 && dailyReport.Days.Sum(x => x.NetCollections) == 3000 &&
            dailyReport.CurrentOutstanding == 0, "Sales report reconciles actual collections and non-cash exchange credit");
        Check(dailyReport.Days.Any(x => x.MissingCostLines > 0 && x.GrossProfit is null),
            "Unknown sale cost never appears as full gross profit");
        long trackedId = creditSession.CreateStagedProduct(otherScope.BusinessId, otherScope.LocationId, otherScope.SettingsRevision,
            new("Tracked report item", "PCS", 1000, TrackStock: true));
        var trackedItem = creditSession.ReadPosPreviewProduct(otherScope.BusinessId, otherScope.LocationId, trackedId);
        var trackedUnit = trackedItem.Units.Single(x => x.IsBase);
        var purchase = creditSession.PostOperationalPurchase(otherScope,
            [new ReceiptInput(trackedId, trackedItem.Revision, trackedUnit.Id, 10, 600)], 6000, null, null, 0, 6000, true, false);
        creditSession.AcknowledgePendingPurchase(otherScope, purchase);
        var trackedCart = new PosPreviewCart();
        trackedCart.Add(trackedItem.Select(trackedUnit.Id), 3);
        var trackedSale = creditSession.PostOperationalSale(otherScope, trackedCart.Lines, 3000, 0, 3000, 0, true);
        creditSession.AcknowledgePendingSale(otherScope, trackedSale);
        creditSession.ReturnFullSale(otherScope, trackedSale.Receipt!.Id, 0, 1000, "Report test return", 1, 3000, 3000, 1, 0);
        var tradingReport = creditSession.ReadEssentialSalesReport(otherScope, reportDate.AddDays(-1), reportDate.AddDays(1));
        var stockRow = tradingReport.Stock.Single(x => x.ProductId == trackedId);
        Check(tradingReport.Days.Sum(x => x.NetPurchases) == 6000 &&
            tradingReport.Days.Sum(x => x.KnownCost) == 1200 &&
            tradingReport.Days.Sum(x => x.KnownGrossProfit) == 800 &&
            stockRow.Quantity == 8 && stockRow.Value == 4800,
            "Purchase, partial return, original cost profit and current stock reconcile");
        Check(tradingReport.Closings.Count == 1 && tradingReport.Closings.Single().Expected == 2500 &&
            tradingReport.Closings.Single().Counted == 2400 && tradingReport.Closings.Single().Difference == -100,
            "Closing report reconciles closed register and excludes open register");
        Check(tradingReport.Outstanding.Count == 0, "Settled invoices and exchanges leave no outstanding");
        KhataService.Post(databasePath, otherScope, party, Guid.NewGuid().ToString("N"), 700, "Existing debt report fixture");
        var debtReport = creditSession.ReadEssentialSalesReport(otherScope, reportDate.AddDays(-1), reportDate.AddDays(1));
        Check(debtReport.CurrentOutstanding == 0 && debtReport.Outstanding.Single().PartyId == party &&
            debtReport.Outstanding.Single().KhataDue == 700 && debtReport.Outstanding.Single().Receivable == 700,
            "Independent Khata is included without creating invoice debt or sales");
        var salesOnly = creditSession.ReadEssentialSalesReport(otherScope, reportDate.AddDays(-1), reportDate.AddDays(1), ReportSection.Sales);
        var debtOnly = creditSession.ReadEssentialSalesReport(otherScope, reportDate.AddDays(-1), reportDate.AddDays(1), ReportSection.Outstanding);
        var stockOnly = creditSession.ReadEssentialSalesReport(otherScope, reportDate.AddDays(-1), reportDate.AddDays(1), ReportSection.Stock);
        Check(salesOnly.Days.Sum(x => x.NetSales) == debtReport.Days.Sum(x => x.NetSales) &&
            salesOnly.Days.Sum(x => x.NetCollections) == debtReport.Days.Sum(x => x.NetCollections) &&
            salesOnly.Stock.Count == 0 && salesOnly.Outstanding.Count == 0 && salesOnly.Closings.Count == 0,
            "Sales-only report excludes unrelated report sections");
        Check(debtOnly.Outstanding.SequenceEqual(debtReport.Outstanding) &&
            debtOnly.CurrentOutstanding == debtReport.CurrentOutstanding && debtOnly.Stock.Count == 0 &&
            debtOnly.Days.All(x => x.NetSales == 0), "Outstanding-only report reconciles with full report");
        Check(stockOnly.Stock.SequenceEqual(debtReport.Stock) && stockOnly.Outstanding.Count == 0,
            "Stock-only report matches full report");
        long anotherParty = creditSession.CreateStagedParty(otherScope.BusinessId, otherScope.LocationId,
            otherScope.SettingsRevision, new("Second synthetic customer", PartyTradingRole.Customer));
        KhataService.Post(databasePath, otherScope, anotherParty, Guid.NewGuid().ToString("N"), 1300, "Second report fixture");
        var groupedReport = creditSession.ReadEssentialSalesReport(otherScope, reportDate.AddDays(-1), reportDate.AddDays(1), ReportSection.Outstanding);
        Check(groupedReport.Outstanding.Count == 2 && groupedReport.Outstanding.Sum(x => x.Receivable) == 2000 &&
            groupedReport.Outstanding.Single(x => x.PartyId == anotherParty).KhataDue == 1300 &&
            groupedReport.Outstanding.Single(x => x.PartyId == party).KhataDue == 700,
            "Batched outstanding separates multiple parties");
        foreach (var entry in groupedReport.Outstanding)
        {
            var ledger = PartyLedgerService.Read(databasePath, otherScope, entry.PartyId);
            Check(ledger.ReceivablePaise == entry.Receivable && ledger.PayablePaise == entry.SupplierDue,
                "Bulk outstanding equals individual validated ledger");
        }
        try
        {
            creditSession.PostExchange(otherScope, Guid.NewGuid().ToString("N"), originalId, null, null, null,
                2000, 2000, replacementCart.Lines, 3000, 1000, 0, false, "Duplicate exchange");
            throw new Exception("Duplicate exchange accepted");
        }
        catch (InvalidOperationException) { Check(true, "Duplicate exchange denied"); }
        scope = workspace.SelectOwnerBusiness(scope.BusinessId, scope.LocationId);
        session = workspace.OwnerSession!;
        try
        {
            session.ReadOrderPaymentHistory(scope, doc);
            throw new Exception("Cross-business payment history disclosed");
        }
        catch (InvalidOperationException) { Check(true, "Cross-business history blocked"); }
#if BUSINESSLITE_ISSUER_CONTRACT
        string revokeFile = ownerIssuer.Revoke(issuedLicenceId, DateTime.UtcNow);
        Check(liveLicence.Activate(OfflineLicense.ReadSignedLicenceFile(revokeFile)).Status == "Revoked",
#else
        Check(liveLicence.Activate(Sign(2, 2, machine, start.AddHours(4), revoked: true)).Status == "Revoked",
#endif
            "Signed revocation imported while owner session remains open");
        try
        {
            session.PostOperationalSale(scope, cart.Lines, 2000, 2000, 0, 2000, false);
            throw new Exception("Revoked licence permitted sale");
        }
        catch (UnauthorizedAccessException)
        {
            Check(true, "Open owner session cannot post after signed revocation");
        }
        using var db = LocalDatabase.Open(databasePath);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Documents WHERE State='Posted';";
        Check(Convert.ToInt64(command.ExecuteScalar()) == 15, "Denied sale preserves posted invoices");
        command.CommandText = "SELECT COUNT(*) FROM Payments;";
        Check(Convert.ToInt64(command.ExecuteScalar()) == 20, "Denied sale creates no extra payment");
    }
    Check(new OfflineLicense(livePath, device, protector, keys).Check().Status == "Revoked",
        "Revoked business installation remains blocked after restart");
    Console.WriteLine("ALL OFFLINE LICENCE TESTS PASS");

    string Sign(long id, long revision, string code, DateTime? expiry, string product = "BusinessLite", bool revoked = false)
    {
        var payload = new LicensePayload
        {
            SchemaVersion = 2,
            Revision = revision,
            LicenseId = id,
            CustomerId = 1,
            ProductId = 1,
            ProductCode = product,
            MachineCode = code,
            IssuedAtUtc = start,
            ValidFromUtc = start,
            ExpiresAtUtc = expiry,
            IsLifetime = !expiry.HasValue,
            IsRevoked = revoked
        };
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, json);
        return JsonSerializer.Serialize(new LicenseEnvelope
        {
            Algorithm = "ECDSA-P256-SHA256",
            KeyId = "test",
            Payload = Convert.ToBase64String(bytes),
            Signature = Convert.ToBase64String(issuer.SignData(bytes, HashAlgorithmName.SHA256))
        }, json);
    }
}
finally { Directory.Delete(folder, true); }

static void Check(bool pass, string name)
{
    if (!pass) throw new Exception("FAIL " + name);
    Console.WriteLine("PASS " + name);
}
