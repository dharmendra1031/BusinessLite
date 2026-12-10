using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Licensing;
using Dharmu.Security.Core.Licensing;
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
    string path = Path.Combine(folder, "licence.state");
    var runtime = new OfflineLicense(path, device, protector, keys);
    DateTime start = new(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);
    string machine = runtime.ComputerId;
    var signed = Sign(1, 1, machine, start.AddHours(2));
    Check(runtime.Evaluate(signed, start).Status == "StateMissing", "Missing state cannot activate");
    runtime.InitializeNewState(start);
    Check(runtime.Evaluate(null, start).Status == "NotActivated", "New state not activated");
    Check(runtime.Evaluate(Sign(1, 1, "OTHER-PC", start.AddHours(2)), start).Status == "MachineMismatch", "Signed other machine denied");
    Check(runtime.Evaluate(Sign(1, 1, machine, start.AddHours(2), product: "Other"), start).Status == "ProductMismatch", "Wrong product denied");
    Check(runtime.Evaluate(Sign(1, 1, machine, null), start).Status == "FixedExpiryRequired", "Lifetime denied");
    var envelope = JsonSerializer.Deserialize<LicenseEnvelope>(signed, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    byte[] signature = Convert.FromBase64String(envelope.Signature);
    signature[0] ^= 1;
    var tampered = JsonSerializer.Serialize(new LicenseEnvelope { Algorithm = envelope.Algorithm, KeyId = envelope.KeyId, Payload = envelope.Payload, Signature = Convert.ToBase64String(signature) }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    Check(runtime.Evaluate(tampered, start).Status == "InvalidSignature", "Tampered signature denied");
    Check(runtime.Evaluate(signed, start).IsValid, "Fixed-date licence activated");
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
