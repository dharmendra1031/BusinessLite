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

    private sealed class TestDevice : IMachineIdentityProvider, IDisposable
    {
        private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public byte[] ExportPublicKey() => key.ExportSubjectPublicKeyInfo();
        public string GetMachineCode() => Convert.ToHexString(SHA256.HashData(ExportPublicKey()));
        public byte[] Sign(byte[] data) => key.SignData(data, HashAlgorithmName.SHA256);
        public void Dispose() => key.Dispose();
    }
}
