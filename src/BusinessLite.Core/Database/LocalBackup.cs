using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

internal sealed record BackupInfo(string InstallationId, long Businesses, long PostedDocuments, long Payments,
    long Products, long SnapshotBytes, DateTimeOffset CreatedUtc);

// Internal foundation only. The future host must authorize installation-wide access,
// require protected staging storage, and serialize backup/restore maintenance.
// No live restore, activation state, external file export or UI entry point here.
internal static class LocalBackup
{
    private const int ChunkSize = 1024 * 1024;
    private const int HeaderSize = 48;
    private const int TagSize = 16;
    private const long MaximumBytes = 64L * 1024 * 1024 * 1024;
    private const int Iterations = 600_000;
    private static ReadOnlySpan<byte> Magic => "BLBACK01"u8;

    internal static BackupInfo Create(string databasePath, string destination, string passphrase,
        Action<string>? authorizeSnapshot = null, Action? authorizePublication = null)
    {
        ValidatePassphrase(passphrase);
        databasePath = Path.GetFullPath(databasePath);
        destination = Path.GetFullPath(destination);
        RequirePackagePath(destination);
        string parent = Path.GetDirectoryName(databasePath)!;
        string outputParent = Path.GetDirectoryName(destination)!;
        if (Path.GetRelativePath(parent, outputParent) is "." ||
            !Directory.Exists(outputParent) || File.Exists(destination))
            throw new IOException("Choose an existing separate backup folder and a new file.");
        string stage = NewStage(parent);
        string temporary = Path.Combine(outputParent, ".businesslite-" + Guid.NewGuid().ToString("N") + ".partial");
        bool ownsTemporary = false;
        try
        {
            string snapshot = Path.Combine(stage, "snapshot.db");
            using (var source = LocalDatabase.Open(databasePath))
            using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = snapshot,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
                ForeignKeys = true
            }.ToString()))
            {
                copy.Open();
                source.BackupDatabase(copy);
                using var cmd = copy.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode=WAL;";
                if (!string.Equals(cmd.ExecuteScalar() as string, "wal", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Snapshot journal mode unavailable.");
            }
            var created = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var info = ValidateSnapshot(snapshot, created);
            authorizeSnapshot?.Invoke(snapshot);
            EnsureStandalone(snapshot);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemporary = true;
                Encrypt(snapshot, output, passphrase, created);
                output.Flush(flushToDisk: true);
            }
            string verified = Path.Combine(stage, "verified.db");
            var verifiedTime = Decrypt(temporary, verified, passphrase);
            var verifiedInfo = ValidateSnapshot(verified, verifiedTime);
            EnsureStandalone(verified);
            if (info != verifiedInfo)
                throw new InvalidOperationException("Backup verification mismatch.");
            // Same-directory publication without replacing any existing backup.
            authorizePublication?.Invoke();
            File.Move(temporary, destination, overwrite: false);
            ownsTemporary = false;
            return info;
        }
        finally
        {
            try { if (ownsTemporary) File.Delete(temporary); }
            finally { Directory.Delete(stage, recursive: true); }
        }
    }

    // Verifies an imported package in private staging; never replaces the active database.
    internal static BackupInfo Inspect(string package, string protectedDirectory, string passphrase,
        Action<string>? authorizeSnapshot = null)
        => InspectWithMetadata(package, protectedDirectory, passphrase,
            (snapshot, _) => authorizeSnapshot?.Invoke(snapshot));

    internal static BackupInfo InspectWithMetadata(string package, string protectedDirectory, string passphrase,
        Action<string, BackupInfo> inspect)
    {
        ValidatePassphrase(passphrase);
        package = Path.GetFullPath(package);
        RequirePackagePath(package);
        string stage = NewStage(Path.GetFullPath(protectedDirectory));
        try
        {
            string snapshot = Path.Combine(stage, "snapshot.db");
            var created = Decrypt(package, snapshot, passphrase);
            var info = ValidateSnapshot(snapshot, created);
            inspect(snapshot, info);
            return info;
        }
        finally { Directory.Delete(stage, recursive: true); }
    }

    private static void ValidatePassphrase(string passphrase)
    {
        ArgumentNullException.ThrowIfNull(passphrase);
        if (passphrase.Length is < 16 or > 256 || string.IsNullOrWhiteSpace(passphrase))
            throw new ArgumentException("Use a unique recovery passphrase of 16–256 characters.");
    }

    private static void RequirePackagePath(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".blbackup", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a .blbackup file.");
    }

    private static string NewStage(string parent)
    {
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("Protected staging folder unavailable.");
        string stage = Path.Combine(parent, ".backup-stage-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(stage);
        else Directory.CreateDirectory(stage, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return stage;
    }

    private static void EnsureStandalone(string path)
    {
        if (File.Exists(path + "-wal") && new FileInfo(path + "-wal").Length != 0)
            throw new InvalidOperationException("Snapshot has uncheckpointed WAL data.");
    }

    internal static BackupInfo ValidateSnapshot(string path, DateTimeOffset created)
    {
        // LocalDatabase.Open checks application identity, schema version and table set.
        // Exact DDL comparison also rejects changed triggers, indexes and added views.
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA trusted_schema=OFF;";
        cmd.ExecuteNonQuery();
        using var expected = new SqliteConnection("Data Source=:memory:;Pooling=False");
        expected.Open();
        using (var schema = expected.CreateCommand())
        using (var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.Schema.sql")
            ?? throw new InvalidOperationException("Missing canonical schema."))
        using (var reader = new StreamReader(resource))
        {
            schema.CommandText = reader.ReadToEnd();
            schema.ExecuteNonQuery();
        }
        const string ddl = "SELECT type,name,tbl_name,sql FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' ORDER BY type,name;";
        cmd.CommandText = ddl;
        using (var expectedCommand = expected.CreateCommand())
        {
            expectedCommand.CommandText = ddl;
            using var referenceRows = expectedCommand.ExecuteReader();
            using var rows = cmd.ExecuteReader();
            while (referenceRows.Read())
            {
                if (!rows.Read()) throw new InvalidDataException("Backup schema mismatch.");
                for (int i = 0; i < 4; i++)
                    if (!Equals(referenceRows.GetValue(i), rows.GetValue(i)))
                        throw new InvalidDataException("Backup schema mismatch.");
            }
            if (rows.Read()) throw new InvalidDataException("Backup schema mismatch.");
        }
        cmd.CommandText = "PRAGMA integrity_check;";
        using (var rows = cmd.ExecuteReader())
            if (!rows.Read() || rows.GetString(0) != "ok" || rows.Read())
                throw new InvalidDataException("Backup database integrity check failed.");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        using (var rows = cmd.ExecuteReader())
            if (rows.Read()) throw new InvalidDataException("Backup foreign key check failed.");

        // Basic cross-row invariants, not a substitute for complete restore reconciliation.
        cmd.CommandText = """
            SELECT EXISTS(SELECT 1 FROM Documents d WHERE d.State='Posted' AND
                (d.TotalPaise<>COALESCE((SELECT SUM(l.NetPaise) FROM DocumentLines l
                    WHERE l.BusinessId=d.BusinessId AND l.DocumentId=d.Id),0)
                OR d.SubtotalPaise<>COALESCE((SELECT SUM(l.GrossPaise) FROM DocumentLines l
                    WHERE l.BusinessId=d.BusinessId AND l.DocumentId=d.Id),0)))
            OR EXISTS(SELECT 1 FROM Payments p WHERE
                (SELECT COALESCE(SUM(a.AppliedPaise),0) FROM PaymentAllocations a
                    WHERE a.BusinessId=p.BusinessId AND a.PaymentId=p.Id)>p.AmountPaise)
            OR EXISTS(SELECT 1 FROM CashRegisterSessions s WHERE s.State='Closed' AND
                s.ExpectedPaise<>s.OpeningPaise+COALESCE((SELECT SUM(m.DeltaPaise)
                    FROM CashRegisterMovements m WHERE m.BusinessId=s.BusinessId AND m.SessionId=s.Id),0));
            """;
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
            throw new InvalidDataException("Backup financial totals require reconciliation.");
        cmd.CommandText = """
            SELECT InstallationId,(SELECT COUNT(*) FROM Businesses),
                (SELECT COUNT(*) FROM Documents WHERE State='Posted'),
                (SELECT COUNT(*) FROM Payments),(SELECT COUNT(*) FROM BusinessProducts)
            FROM InstallationSettings WHERE Id=1;
            """;
        using var result = cmd.ExecuteReader();
        if (!result.Read() || !Guid.TryParse(result.GetString(0), out _))
            throw new InvalidDataException("Backup installation identity unavailable.");
        return new(result.GetString(0), result.GetInt64(1), result.GetInt64(2), result.GetInt64(3),
            result.GetInt64(4), new FileInfo(path).Length, created);
    }

    // V1 header: magic(8), salt(16), random nonce prefix(8), plaintext length(8),
    // UTC Unix seconds(8). Fixed-size AES-GCM chunks use a unique 32-bit counter
    // nonce suffix and authenticate the complete header. Length fixes the final
    // chunk boundary; reject missing, reordered, duplicated or trailing bytes.
    private static void Encrypt(string snapshot, Stream output, string passphrase, DateTimeOffset created)
    {
        using var input = File.OpenRead(snapshot);
        long length = input.Length;
        ValidateLength(length);
        byte[] header = new byte[HeaderSize];
        Magic.CopyTo(header);
        RandomNumberGenerator.Fill(header.AsSpan(8, 24));
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(32, 8), length);
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(40, 8), created.ToUnixTimeSeconds());
        output.Write(header);
        Transform(input, output, header, passphrase, length, encrypt: true);
    }

    private static DateTimeOffset Decrypt(string package, string snapshot, string passphrase)
    {
        using var input = File.OpenRead(package);
        byte[] header = new byte[HeaderSize];
        input.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(Magic))
            throw new InvalidDataException("Unsupported backup format.");
        long length = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(32, 8));
        ValidateLength(length);
        long chunks = (length + ChunkSize - 1) / ChunkSize;
        if (input.Length != HeaderSize + length + chunks * TagSize)
            throw new InvalidDataException("Backup package length mismatch.");
        using var output = new FileStream(snapshot, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Transform(input, output, header, passphrase, length, encrypt: false);
        output.Flush(flushToDisk: true);
        return DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(40, 8)));
    }

    private static void ValidateLength(long length)
    {
        if (length is <= 0 or > MaximumBytes)
            throw new InvalidDataException("Unsupported snapshot size.");
    }

    private static void Transform(Stream input, Stream output, byte[] header, string passphrase, long length, bool encrypt)
    {
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(passphrase, header.AsSpan(8, 16), Iterations, HashAlgorithmName.SHA256, 32);
        byte[] plain = new byte[ChunkSize], cipher = new byte[ChunkSize], tag = new byte[TagSize];
        byte[] nonce = new byte[12];
        header.AsSpan(24, 8).CopyTo(nonce);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            uint counter = 0;
            for (long remaining = length; remaining > 0;)
            {
                int count = (int)Math.Min(remaining, ChunkSize);
                BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), counter++);
                if (encrypt)
                {
                    input.ReadExactly(plain.AsSpan(0, count));
                    aes.Encrypt(nonce, plain.AsSpan(0, count), cipher.AsSpan(0, count), tag, header);
                    output.Write(cipher.AsSpan(0, count));
                    output.Write(tag);
                }
                else
                {
                    input.ReadExactly(cipher.AsSpan(0, count));
                    input.ReadExactly(tag);
                    aes.Decrypt(nonce, cipher.AsSpan(0, count), tag, plain.AsSpan(0, count), header);
                    output.Write(plain.AsSpan(0, count));
                }
                remaining -= count;
            }
            if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected backup data.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}
