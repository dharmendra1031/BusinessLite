using System.Buffers.Binary;
using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal enum MasterImageKind { Category, Product, Unit }

public sealed partial class OwnerPreviewSession
{
    // A bounded normalized PNG is stored in SQLite, so the existing encrypted
    // snapshot includes it. UI callers must decode and re-encode imports.
    private static void ValidateMasterImage(byte[] content)
    {
        if (content.Length is < 33 or > 300000 ||
            !content.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !content.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(8, 4)) != 13)
            throw new ArgumentException("Choose a normalized PNG photo.");
        uint width = BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(16, 4));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(20, 4));
        if (width is < 1 or > 256 || height is < 1 or > 256)
            throw new ArgumentException("Photo dimensions must not exceed 256 × 256.");
    }

    private static void RequireImageTarget(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, MasterImageKind kind, long id)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = kind switch
        {
            MasterImageKind.Category => "SELECT EXISTS(SELECT 1 FROM Categories WHERE BusinessId=$b AND Id=$id);",
            MasterImageKind.Product => "SELECT EXISTS(SELECT 1 FROM BusinessProducts WHERE BusinessId=$b AND Id=$id);",
            MasterImageKind.Unit => "SELECT EXISTS(SELECT 1 FROM Units WHERE Id=$id);",
            _ => throw new ArgumentException("Invalid photo target.")
        };
        cmd.Parameters.AddWithValue("$id", id);
        if (kind != MasterImageKind.Unit) cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 1) throw new ArgumentException("Photo target is unavailable in this shop.");
    }

    internal byte[]? ReadMasterImage(long businessId, long locationId, MasterImageKind kind, long id)
        => ExecuteCatalogueTransaction<byte[]?>(businessId, locationId, null, false, (db, tx, scope) =>
        {
            RequireImageTarget(db, tx, scope, kind, id);
            if (!MasterImageSchemaMigration.IsAvailable(db, tx)) return null;
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT Content FROM MasterImages WHERE BusinessId=$b AND Kind=$kind AND TargetId=$id;";
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$kind", kind.ToString());
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteScalar() as byte[];
        });

    internal bool SaveMasterImage(long businessId, long locationId, long settingsRevision,
        MasterImageKind kind, long id, byte[]? content)
    {
        byte[]? photo = content?.ToArray();
        if (photo is not null) ValidateMasterImage(photo);
        return ExecuteCatalogueTransaction(businessId, locationId, settingsRevision, true, (db, tx, scope) =>
        {
            RequireImageTarget(db, tx, scope, kind, id);
            if (photo is null && !MasterImageSchemaMigration.IsAvailable(db, tx)) return true;
            MasterImageSchemaMigration.Apply(db, tx);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = photo is null
                ? "DELETE FROM MasterImages WHERE BusinessId=$b AND Kind=$kind AND TargetId=$id;"
                : """
                  INSERT INTO MasterImages(BusinessId,Kind,TargetId,CategoryId,BusinessProductId,UnitId,Content)
                  VALUES($b,$kind,$id,$category,$product,$unit,$photo)
                  ON CONFLICT(BusinessId,Kind,TargetId) DO UPDATE SET Content=excluded.Content;
                  """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$kind", kind.ToString());
            cmd.Parameters.AddWithValue("$id", id);
            if (photo is not null)
            {
                cmd.Parameters.AddWithValue("$category", kind == MasterImageKind.Category ? (object)id : DBNull.Value);
                cmd.Parameters.AddWithValue("$product", kind == MasterImageKind.Product ? (object)id : DBNull.Value);
                cmd.Parameters.AddWithValue("$unit", kind == MasterImageKind.Unit ? (object)id : DBNull.Value);
                cmd.Parameters.Add("$photo", SqliteType.Blob).Value = photo;
            }
            int changed = cmd.ExecuteNonQuery();
            if (changed != 0)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
                    VALUES($b,$actor,$action,'MasterImage',$now,$summary);
                    """;
                cmd.Parameters.AddWithValue("$b", scope.BusinessId);
                cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
                cmd.Parameters.AddWithValue("$action", photo is null ? "RemoveMasterImage" : "SaveMasterImage");
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                cmd.Parameters.AddWithValue("$summary", kind + " #" + id);
                cmd.ExecuteNonQuery();
            }
            return true;
        }, allowOperationalWrite: true);
    }
}
