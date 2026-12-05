using System.Diagnostics;
using System.Globalization;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

public enum ProductField { None, Name, Unit, Barcode, Price }
public enum ProductOperationError { None, AccessDenied, InvalidInput, Constraint, Unavailable }

public sealed record ProductDraftValidation(ProductField Field, string? Message, long? PricePaise)
{
    public bool IsValid => Field == ProductField.None;
}

public sealed record ProductOperationResult<T>(T Value, ProductOperationError Error, string? Message)
{
    public bool Succeeded => Error == ProductOperationError.None;
}

// Shared application boundary for both native UI implementations.
// The existing session remains responsible for authorization and atomic persistence.
public static class ProductApplicationService
{
    public static ProductDraftValidation ValidateDraft(
        bool creating, string name, StandardUnit? unit, string barcode, string price)
    {
        if (creating)
        {
            if (string.IsNullOrWhiteSpace(name))
                return new(ProductField.Name, "Enter the product name.", null);
            if (unit is null)
                return new(ProductField.Unit, "Select a base unit.", null);
            try { OwnerPreviewSession.NormalizeBarcode(barcode); }
            catch (ArgumentException ex)
            {
                return new(ProductField.Barcode, ex.Message, null);
            }
        }

        string value = price.Trim();
        if (value.Length == 0)
            return new(ProductField.None, null, null);

        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal amount) ||
            amount <= 0 || amount > 1000000000m || decimal.Round(amount, 2) != amount)
        {
            return new(ProductField.Price,
                "Enter a positive price with at most two decimal places, or leave blank.", null);
        }

        return new(ProductField.None, null, (long)(amount * 100));
    }

    public static string FormatPrice(long? pricePaise) =>
        pricePaise.HasValue
            ? (pricePaise.Value / 100m).ToString("0.00", CultureInfo.InvariantCulture)
            : "Not set";

    public static ProductOperationResult<long> Save(
        OwnerPreviewSession session, OwnerBusinessPreview scope,
        NewStagedProduct? input, StagedProduct? existing, long? pricePaise)
    {
        try
        {
            long value = input is not null
                ? session.CreateStagedProduct(scope.BusinessId, scope.LocationId, scope.SettingsRevision, input)
                : session.UpdateStagedPrice(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
                    (existing ?? throw new ArgumentException("Select a product.")).Id,
                    existing.Revision, pricePaise);
            return new(value, ProductOperationError.None, null);
        }
        catch (UnauthorizedAccessException)
        {
            return new(0, ProductOperationError.AccessDenied, "Owner access denied or expired. Sign in again.");
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            ReportFailure("Save", ex);
            return new(0, ProductOperationError.Constraint,
                "Check the SKU or barcode for duplicates or invalid data. Your entries are retained.");
        }
        catch (ArgumentException ex)
        {
            return new(0, ProductOperationError.InvalidInput, ex.Message);
        }
        catch (Exception ex)
        {
            ReportFailure("Save", ex);
            return new(0, ProductOperationError.Unavailable,
                "Save could not be confirmed. Check the catalogue before retrying.");
        }
    }

    public static ProductOperationResult<IReadOnlyList<StagedProduct>> Search(
        OwnerPreviewSession session, OwnerBusinessPreview scope, string query)
    {
        try
        {
            return new(session.SearchStagedProducts(scope.BusinessId, scope.LocationId, query),
                ProductOperationError.None, null);
        }
        catch (UnauthorizedAccessException)
        {
            return new(Array.Empty<StagedProduct>(), ProductOperationError.AccessDenied,
                "Owner access denied or expired.");
        }
        catch (Exception ex)
        {
            ReportFailure("Search", ex);
            return new(Array.Empty<StagedProduct>(), ProductOperationError.Unavailable,
                "Catalogue could not be loaded. Try again.");
        }
    }

    private static void ReportFailure(string operation, Exception exception)
    {
        // Avoid logging product data, credentials, SQL parameter values or paths.
        string detail = exception is SqliteException sqlite
            ? $"SQLite {sqlite.SqliteErrorCode}/{sqlite.SqliteExtendedErrorCode}"
            : exception.GetType().Name;
        Trace.TraceError("Product {0} failed: {1}", operation, detail);
    }
}
