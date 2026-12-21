using System.Text.Json;
using Dharmu.Security.Core.Licensing;
using Dharmu.Security.Core.Machine;
using Dharmu.Security.Core.Secrets;
using Dharmu.Security.Windows.Machine;
using Dharmu.Security.Windows.Secrets;

namespace BusinessLite.Licensing;

public sealed record LicenceStatus(string Status, DateTime? ExpiresUtc = null)
{
    public bool IsValid => Status == "Valid";
}

public sealed class OfflineLicense
{
    private const string ProductCode = "BusinessLite";
    private readonly string statePath;
    private readonly IMachineIdentityProvider device;
    private readonly ISecretProtector protector;
    private readonly IReadOnlyDictionary<string, string> publicKeys;

    // Release trust anchors must be explicitly approved and compiled in.
    // No user-entered public key and no private issuer key.
    private static readonly IReadOnlyDictionary<string, string> TrustedKeys =
        new Dictionary<string, string>();

    public OfflineLicense(string statePath) : this(statePath, new WindowsMachineIdentityProvider(),
        new DpapiSecretProtector(), TrustedKeys)
    { }

    internal OfflineLicense(string statePath, IMachineIdentityProvider device,
        ISecretProtector protector, IReadOnlyDictionary<string, string> publicKeys)
    {
        this.statePath = Path.GetFullPath(statePath);
        this.device = device;
        this.protector = protector;
        this.publicKeys = publicKeys;
    }

    public string ComputerId => device.GetMachineCode();

    // The request contains only the public device identity and its signature.
    // Export does not initialize or modify protected licence state.
    public string CreateActivationRequest() =>
        new ActivationRequestGenerator(device).Generate(ProductCode, DateTime.UtcNow);

    // File import only reads the existing signed envelope. Activation still uses Evaluate.
    public static string ReadSignedLicenceFile(string filePath)
    {
        const int maxCharacters = 65536;
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is 0 or > (maxCharacters * 4L + 4))
            throw new InvalidDataException("Unsupported licence file size.");
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        string envelope = reader.ReadToEnd().Trim();
        if (envelope.Length is 0 or > maxCharacters)
            throw new InvalidDataException("Unsupported licence envelope length.");
        return envelope;
    }

    public LicenceStatus Check() => Evaluate(null, DateTime.UtcNow);
    public LicenceStatus Activate(string signedEnvelope) => Evaluate(signedEnvelope, DateTime.UtcNow);

    // To be called only by an authorized fresh-install provisioner after SDK keys exist.
    // Not a recovery or automatic startup operation. Not exposed in either UI.
    internal void InitializeNewState(DateTime now)
    {
        using var gate = Lock();
        if (File.Exists(statePath) || File.Exists(statePath + ".initialized"))
            throw new InvalidOperationException("Existing licence state cannot be initialized again.");
        // Reserve a persistent marker before creating state. Failed initialization requires recovery.
        using (var marker = new FileStream(statePath + ".initialized", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            marker.Flush(true);
        var state = new State(ComputerId, now, null);
        Write(state);
    }

    internal LicenceStatus Evaluate(string? candidate, DateTime now)
    {
        try
        {
            if (now.Kind != DateTimeKind.Utc) return new("InvalidClock");
            using var gate = Lock();
            if (!File.Exists(statePath) || !File.Exists(statePath + ".initialized"))
                return new("StateMissing");
            var state = JsonSerializer.Deserialize<State>(protector.Unprotect(File.ReadAllText(statePath)))
                ?? throw new InvalidDataException("Missing state.");
            string machine = ComputerId;
            if (state.Machine != machine || state.LastUtc.Kind != DateTimeKind.Utc ||
                state.LastUtc == default)
                return new("StateInvalid");
            if (now < state.LastUtc) return new("ClockRollback");

            var validator = new EcdsaLicenseValidator();
            LicenseValidationResult? current = state.Envelope is null ? null :
                validator.Validate(state.Envelope, publicKeys, ProductCode, machine, now);
            if (current is not null && current.Status != LicenseValidationStatus.Valid &&
                current.Status != LicenseValidationStatus.Expired &&
                current.Status != LicenseValidationStatus.Revoked)
                return new("StateInvalid");
            // Persist observed time even when the installed licence has expired.
            state = state with { LastUtc = now };
            if (candidate is not null)
            {
                if (candidate.Length == 0 || candidate.Length > 65536)
                { Write(state); return new("InvalidFormat"); }
                var next = validator.Validate(candidate, publicKeys, ProductCode, machine, now);
                bool revocation = next.Status == LicenseValidationStatus.Revoked;
                if ((!next.IsValid && !revocation) || next.License is null)
                { Write(state); return new(next.Status.ToString(), next.License?.ExpiresAtUtc); }
                var payload = next.License;
                if (revocation && (current?.License is not { } revokedTarget ||
                    payload.LicenseId != revokedTarget.LicenseId ||
                    (candidate != state.Envelope && payload.Revision <= revokedTarget.Revision)))
                { Write(state); return new("StaleLicence"); }
                if (payload.IsLifetime || !payload.ExpiresAtUtc.HasValue || now < payload.IssuedAtUtc)
                { Write(state); return new("FixedExpiryRequired"); }
                if (current?.License is { } old && candidate != state.Envelope)
                {
                    bool replacement = payload.LicenseId != old.LicenseId &&
                        payload.ReplacesLicenseId == old.LicenseId;
                    bool revision = payload.LicenseId == old.LicenseId &&
                        payload.Revision > old.Revision && (!old.IsRevoked || revocation);
                    if (!replacement && !revision)
                    { Write(state); return new("StaleLicence"); }
                }
                state = state with { Envelope = candidate };
                current = next;
            }
            Write(state);
            if (current?.License is not { } installed)
                return new("NotActivated");
            if (installed.IsLifetime || !installed.ExpiresAtUtc.HasValue || now < installed.IssuedAtUtc)
                return new("FixedExpiryRequired");
            return new(current.Status.ToString(), installed.ExpiresAtUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.Security.Cryptography.CryptographicException or JsonException or
            InvalidOperationException or FormatException or ArgumentException)
        {
            return new("StateOrDeviceUnavailable");
        }
    }

    private FileStream Lock() => new(statePath + ".lock", FileMode.OpenOrCreate,
        FileAccess.ReadWrite, FileShare.None);

    private void Write(State state)
    {
        string temp = statePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(protector.Protect(JsonSerializer.Serialize(state)));
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, statePath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private sealed record State(string Machine, DateTime LastUtc, string? Envelope);
}
