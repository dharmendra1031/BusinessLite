using Microsoft.Data.Sqlite;

namespace BusinessLite.Spike;

// Synthetic benchmark only. Never open the production database here.
public sealed record Product(int Id, string Name, long Price)
{
    public override string ToString() => $"{Name}  |  ₹{Price / 100m:0.00}";
}

public sealed class Store : IDisposable
{
    private readonly SqliteConnection connection;

    public Store(string path, int products)
    {
        connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = false
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=FULL;
            CREATE TABLE IF NOT EXISTS Product (
                Id INTEGER PRIMARY KEY, Name TEXT NOT NULL,
                Barcode TEXT NOT NULL UNIQUE, Price INTEGER NOT NULL CHECK(Price>0),
                Stock INTEGER NOT NULL CHECK(Stock>=0));
            CREATE INDEX IF NOT EXISTS IX_Product_Name ON Product(Name);
            CREATE TABLE IF NOT EXISTS Invoice (
                Id INTEGER PRIMARY KEY, Total INTEGER NOT NULL CHECK(Total>0));
            CREATE TABLE IF NOT EXISTS Line (
                InvoiceId INTEGER NOT NULL REFERENCES Invoice(Id),
                Number INTEGER NOT NULL, ProductId INTEGER NOT NULL REFERENCES Product(Id),
                Price INTEGER NOT NULL CHECK(Price>0),
                PRIMARY KEY(InvoiceId,Number));
            """;
        command.ExecuteNonQuery();
        if (Count("Product") == 0)
        {
            using var transaction = connection.BeginTransaction();
            command.Transaction = transaction;
            command.CommandText = """
                WITH RECURSIVE numbers(n) AS (
                    SELECT 1 UNION ALL SELECT n+1 FROM numbers WHERE n<$count
                )
                INSERT INTO Product SELECT n, printf('product %06d',n),
                    printf('LOCAL%08d',n), 6000, 1000000 FROM numbers;
                WITH RECURSIVE numbers(n) AS (
                    SELECT 1 UNION ALL SELECT n+1 FROM numbers WHERE n<100000
                )
                INSERT INTO Invoice SELECT n,6000 FROM numbers;
                INSERT INTO Line SELECT Id,1,1,6000 FROM Invoice;
                """;
            command.Parameters.AddWithValue("$count", products);
            command.ExecuteNonQuery();
            transaction.Commit();
        }
        if (Count("Product") != products)
            throw new InvalidOperationException("Wrong synthetic fixture size.");
    }

    public List<Product> Search(string text)
    {
        var value = text.Trim();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id,Name,Price FROM Product WHERE Barcode=$code
            UNION ALL
            SELECT Id,Name,Price FROM Product WHERE Name >= $prefix AND Name < $end
                AND Barcode<>$code
            LIMIT 50;
            """;
        command.Parameters.AddWithValue("$code", value.ToUpperInvariant());
        command.Parameters.AddWithValue("$prefix", value.ToLowerInvariant());
        command.Parameters.AddWithValue("$end", value.ToLowerInvariant() + "\uffff");
        using var reader = command.ExecuteReader();
        var results = new List<Product>();
        while (reader.Read())
            results.Add(new Product(reader.GetInt32(0), reader.GetString(1), reader.GetInt64(2)));
        return results;
    }

    public long Checkout(IReadOnlyList<Product> cart)
    {
        if (cart.Count == 0) throw new InvalidOperationException("Empty cart.");
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO Invoice(Total) VALUES($total) RETURNING Id;";
        command.Parameters.AddWithValue("$total", cart.Sum(p => p.Price));
        var id = Convert.ToInt64(command.ExecuteScalar());
        command.Parameters.Clear();
        command.CommandText = """
            UPDATE Product SET Stock=Stock-1
            WHERE Id=$product AND Stock>0 AND Price=$price;
            """;
        var product = command.Parameters.Add("$product", SqliteType.Integer);
        var price = command.Parameters.Add("$price", SqliteType.Integer);
        foreach (var item in cart)
        {
            product.Value = item.Id;
            price.Value = item.Price;
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Stock or price changed.");
        }
        command.Parameters.Clear();
        command.CommandText = "INSERT INTO Line VALUES($invoice,$number,$product,$price);";
        command.Parameters.AddWithValue("$invoice", id);
        var number = command.Parameters.Add("$number", SqliteType.Integer);
        product = command.Parameters.Add("$product", SqliteType.Integer);
        price = command.Parameters.Add("$price", SqliteType.Integer);
        for (int i = 0; i < cart.Count; i++)
        {
            number.Value = i + 1; product.Value = cart[i].Id; price.Value = cart[i].Price;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        return id;
    }

    public long Count(string table) => Scalar(table switch
    {
        "Product" => "SELECT COUNT(*) FROM Product",
        "Invoice" => "SELECT COUNT(*) FROM Invoice",
        "Line" => "SELECT COUNT(*) FROM Line",
        _ => throw new ArgumentException("Unknown benchmark table.")
    });

    public long Stock(int id)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Stock FROM Product WHERE Id=$id";
        command.Parameters.AddWithValue("$id", id);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public long InvalidInvoices() => Scalar("""
        SELECT COUNT(*) FROM Invoice i
        WHERE i.Total <> COALESCE((SELECT SUM(Price) FROM Line WHERE InvoiceId=i.Id),0)
        """);

    private long Scalar(string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public void Dispose() => connection.Dispose();
}
