using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

internal static class MasterImageSchemaMigration
{
    internal const string ImageTableDdl = """
        CREATE TABLE MasterImages (
            BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
            Kind TEXT NOT NULL CHECK(Kind IN ('Category','Product','Unit')),
            TargetId INTEGER NOT NULL CHECK(TargetId>0),
            CategoryId INTEGER,
            BusinessProductId INTEGER,
            UnitId INTEGER REFERENCES Units(Id),
            Content BLOB NOT NULL CHECK(length(Content) BETWEEN 33 AND 300000),
            CHECK(
                (Kind='Category' AND CategoryId IS NOT NULL AND CategoryId=TargetId AND BusinessProductId IS NULL AND UnitId IS NULL)
                OR (Kind='Product' AND BusinessProductId IS NOT NULL AND BusinessProductId=TargetId AND CategoryId IS NULL AND UnitId IS NULL)
                OR (Kind='Unit' AND UnitId IS NOT NULL AND UnitId=TargetId AND CategoryId IS NULL AND BusinessProductId IS NULL)
            ),
            PRIMARY KEY(BusinessId,Kind,TargetId),
            FOREIGN KEY(BusinessId,CategoryId) REFERENCES Categories(BusinessId,Id),
            FOREIGN KEY(BusinessId,BusinessProductId) REFERENCES BusinessProducts(BusinessId,Id)
        ) STRICT;
        """;

    internal static bool IsAvailable(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt64(cmd.ExecuteScalar()) == 11;
    }

    // Only an explicitly authorized image save or private restore preparation
    // can upgrade. Existing document and stock rows are never rewritten.
    internal static void Apply(SqliteConnection db, SqliteTransaction tx)
    {
        RoundOffSchemaMigration.Apply(db, tx);
        if (IsAvailable(db, tx)) return;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = ImageTableDdl;
        cmd.ExecuteNonQuery();
        DatabaseSchemaContract.Validate(db, tx, 11);
        cmd.CommandText = "PRAGMA user_version=11;";
        cmd.ExecuteNonQuery();
    }
}
