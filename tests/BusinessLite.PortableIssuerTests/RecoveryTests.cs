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

    private sealed class TestDevice : IMachineIdentityProvider, IDisposable
    {
        private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public byte[] ExportPublicKey() => key.ExportSubjectPublicKeyInfo();
        public string GetMachineCode() => Convert.ToHexString(SHA256.HashData(ExportPublicKey()));
        public byte[] Sign(byte[] data) => key.SignData(data, HashAlgorithmName.SHA256);
        public void Dispose() => key.Dispose();
    }
}
