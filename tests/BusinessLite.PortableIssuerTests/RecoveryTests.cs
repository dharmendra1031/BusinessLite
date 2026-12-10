using System.Security.Cryptography;
using Dharmu.Security.Core.Licensing;
using Dharmu.Security.Core.Machine;
using Dharmu.Security.LicenseTool;
using Xunit;

public sealed class RecoveryTests
{
    [Fact]
    public void EncryptedTestKeyRecoveryPreservesIssuerAndLedger()
    {
        string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-Issuer-" + Guid.NewGuid().ToString("N"));
        byte[] password = RandomNumberGenerator.GetBytes(32);
        byte[] backup = [];
        byte[] publicKey;
        var now = DateTime.UtcNow;
        using var device = new TestDevice();
        string request = new ActivationRequestGenerator(device).Generate("BusinessLite", now);
        long id;
        try
        {
            using (var original = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                publicKey = original.ExportSubjectPublicKeyInfo();
                backup = original.ExportEncryptedPkcs8PrivateKey(password,
                    new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600000));
                var issuer = new LicenseIssuer(folder, original, "test-only");
                issuer.Issue(request, "BusinessLite", 1, 1, 30, now);
                id = Assert.Single(issuer.List()).LicenseId;
            }

            using var restored = ECDsa.Create();
            Assert.Throws<CryptographicException>(() => restored.ImportEncryptedPkcs8PrivateKey(
                RandomNumberGenerator.GetBytes(32), backup, out _));
            restored.ImportEncryptedPkcs8PrivateKey(password, backup, out int read);
            Assert.Equal(backup.Length, read);
            Assert.Equal(publicKey, restored.ExportSubjectPublicKeyInfo());
            var trusted = new Dictionary<string, string> { ["test-only"] = restored.ExportSubjectPublicKeyInfoPem() };
            var recovered = new LicenseIssuer(folder, restored, "test-only", trusted);
            Assert.Throws<InvalidOperationException>(() => recovered.Issue(request, "BusinessLite", 1, 1, 30, now));
            string path = recovered.Renew(id, 30, now.AddDays(1));
            var validator = new EcdsaLicenseValidator();
            var renewed = validator.Validate(File.ReadAllText(path), trusted, "BusinessLite", device.GetMachineCode(), now.AddDays(1));
            Assert.True(renewed.IsValid);
            Assert.Equal(2L, renewed.License!.Revision);
            recovered.Revoke(id, now.AddDays(2));
            Assert.Equal(LicenseValidationStatus.Revoked,
                validator.Validate(File.ReadAllText(path), trusted, "BusinessLite", device.GetMachineCode(), now.AddDays(2)).Status);
            Assert.Equal(new long[] { 1, 2, 3 }, recovered.History(id).Select(x => x.Revision));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            CryptographicOperations.ZeroMemory(backup);
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TenCustomersHaveIndependentLicencesAndRenewalHistory()
    {
        string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-TenCustomers-" + Guid.NewGuid().ToString("N"));
        var now = DateTime.UtcNow;
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var trusted = new Dictionary<string, string> { ["test-only"] = signer.ExportSubjectPublicKeyInfoPem() };
        var devices = Enumerable.Range(0, 10).Select(_ => new TestDevice()).ToArray();
        try
        {
            var issuer = new LicenseIssuer(folder, signer, "test-only", trusted);
            var validator = new EcdsaLicenseValidator();
            var signed = new string[devices.Length];
            for (int i = 0; i < devices.Length; i++)
            {
                string request = new ActivationRequestGenerator(devices[i]).Generate("BusinessLite", now);
                signed[i] = File.ReadAllText(issuer.Issue(request, "BusinessLite", i + 1, 1, 365, now));
            }

            var records = issuer.List();
            Assert.Equal(10, records.Count);
            Assert.Equal(10, records.Select(x => x.LicenseId).Distinct().Count());
            for (int i = 0; i < devices.Length; i++)
            {
                var record = Assert.Single(issuer.List(i + 1));
                Assert.Equal(devices[i].GetMachineCode(), record.MachineCode);
                Assert.Equal(now.AddDays(365), record.ExpiresAtUtc);
                for (int j = 0; j < devices.Length; j++)
                {
                    var result = validator.Validate(signed[i], trusted, "BusinessLite", devices[j].GetMachineCode(), now);
                    if (i == j)
                        Assert.True(result.IsValid);
                    else
                        Assert.Equal(LicenseValidationStatus.MachineMismatch, result.Status);
                }
            }

            var first = Assert.Single(issuer.List(1));
            var second = Assert.Single(issuer.List(2));
            var later = now.AddDays(1);
            string renewed = File.ReadAllText(issuer.Renew(first.LicenseId, 365, later));
            var renewedResult = validator.Validate(renewed, trusted, "BusinessLite", devices[0].GetMachineCode(), later);
            Assert.True(renewedResult.IsValid);
            Assert.Equal(2L, renewedResult.License!.Revision);
            Assert.Equal(now.AddDays(730), renewedResult.License.ExpiresAtUtc);
            string revoked = File.ReadAllText(issuer.Revoke(second.LicenseId, later));
            Assert.Equal(LicenseValidationStatus.Revoked,
                validator.Validate(revoked, trusted, "BusinessLite", devices[1].GetMachineCode(), later).Status);
            Assert.Equal(new long[] { 1, 2 }, issuer.History(first.LicenseId).Select(x => x.Revision));
            Assert.Equal(new long[] { 1, 2 }, issuer.History(second.LicenseId).Select(x => x.Revision));
            for (int i = 2; i < devices.Length; i++)
            {
                var record = Assert.Single(issuer.List(i + 1));
                Assert.Equal(1L, record.Revision);
                Assert.False(record.IsRevoked);
                Assert.Equal(now.AddDays(365), record.ExpiresAtUtc);
                Assert.True(validator.Validate(signed[i], trusted, "BusinessLite", devices[i].GetMachineCode(), later).IsValid);
            }
            Assert.Equal(10, issuer.List().Count);
        }
        finally
        {
            foreach (var device in devices)
                device.Dispose();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ThousandCustomersScaleAndRemainIndependent()
    {
        const int count = 1000;
        string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-ThousandCustomers-" + Guid.NewGuid().ToString("N"));
        var now = DateTime.UtcNow;
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var trusted = new Dictionary<string, string> { ["test-only"] = signer.ExportSubjectPublicKeyInfoPem() };
        var machines = new string[count];
        var requests = new string[count];
        var paths = new string[count];
        var issueMilliseconds = new double[count];
        var validator = new EcdsaLicenseValidator();
        try
        {
            var issuer = new LicenseIssuer(folder, signer, "test-only", trusted);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < count; i++)
            {
                using var device = new TestDevice();
                machines[i] = device.GetMachineCode();
                requests[i] = new ActivationRequestGenerator(device).Generate("BusinessLite", now);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                paths[i] = issuer.Issue(requests[i], "BusinessLite", i + 1, 1, 365, now);
                issueMilliseconds[i] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Console.WriteLine($"ISSUE count={count} total_ms={elapsed.ElapsedMilliseconds} first_ms={issueMilliseconds[0]:F2} last_ms={issueMilliseconds[^1]:F2} p95_ms={issueMilliseconds.Order().ElementAt(949):F2}");

            Assert.Equal(count, machines.Distinct().Count());
            var reopened = new LicenseIssuer(folder, signer, "test-only", trusted);
            elapsed.Restart();
            var records = reopened.List().OrderBy(x => x.CustomerId).ToArray();
            Console.WriteLine($"LIST count={records.Length} elapsed_ms={elapsed.ElapsedMilliseconds}");
            Assert.Equal(count, records.Length);
            Assert.Equal(count, records.Select(x => x.LicenseId).Distinct().Count());
            Assert.Throws<InvalidOperationException>(() => reopened.Issue(requests[0], "BusinessLite", count + 1, 1, 365, now));

            elapsed.Restart();
            for (int i = 0; i < count; i++)
            {
                string signed = File.ReadAllText(paths[i]);
                var valid = validator.Validate(signed, trusted, "BusinessLite", machines[i], now);
                Assert.True(valid.IsValid);
                Assert.Equal((long)i + 1, valid.License!.CustomerId);
                Assert.Equal(records[i].LicenseId, valid.License.LicenseId);
                Assert.Equal(LicenseValidationStatus.MachineMismatch,
                    validator.Validate(signed, trusted, "BusinessLite", machines[(i + 1) % count], now).Status);
            }
            Console.WriteLine($"VERIFY correct={count} wrong_device={count} elapsed_ms={elapsed.ElapsedMilliseconds}");

            var later = now.AddDays(1);
            elapsed.Restart();
            for (int i = 0; i < 10; i++)
            {
                reopened.Renew(records[i].LicenseId, 365, later);
                reopened.Revoke(records[count - 1 - i].LicenseId, later);
            }
            Console.WriteLine($"UPDATE renew=10 revoke=10 elapsed_ms={elapsed.ElapsedMilliseconds}");
            var final = new LicenseIssuer(folder, signer, "test-only", trusted).List().OrderBy(x => x.CustomerId).ToArray();
            Assert.Equal(count, final.Length);
            for (int i = 0; i < count; i++)
            {
                bool renewed = i < 10;
                bool revoked = i >= count - 10;
                Assert.Equal(records[i].LicenseId, final[i].LicenseId);
                Assert.Equal(renewed || revoked ? 2L : 1L, final[i].Revision);
                Assert.Equal(revoked, final[i].IsRevoked);
                Assert.Equal(now.AddDays(renewed ? 730 : 365), final[i].ExpiresAtUtc);
                var result = validator.Validate(File.ReadAllText(paths[i]), trusted, "BusinessLite", machines[i], later);
                if (revoked)
                    Assert.Equal(LicenseValidationStatus.Revoked, result.Status);
                else
                    Assert.True(result.IsValid);
            }
            long bytes = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
            Console.WriteLine($"LEDGER count={count} active=990 revoked=10 unchanged=980 bytes={bytes}");
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class TestDevice : IMachineIdentityProvider, IDisposable
    {
        private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public byte[] ExportPublicKey() => key.ExportSubjectPublicKeyInfo();
        public string GetMachineCode() => Convert.ToHexString(SHA256.HashData(ExportPublicKey()));
        public byte[] Sign(byte[] data) => key.SignData(data, HashAlgorithmName.SHA256);
        public void Dispose() => key.Dispose();
    }
}
