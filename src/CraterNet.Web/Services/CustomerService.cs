using CraterNet.Web.Data;
using CraterNet.Web.Models;
using Dapper;

namespace CraterNet.Web.Services;

public sealed class CustomerService(Db db)
{
    public async Task<IReadOnlyList<Customer>> ListAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var like = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%";
        var rows = await connection.QueryAsync<Customer>(new CommandDefinition(
            """
            SELECT c.*,
                   (SELECT COUNT(*) FROM invoices i WHERE i.customer_id = c.id) AS InvoiceCount,
                   (SELECT COALESCE(SUM(i.due_amount), 0) FROM invoices i
                     WHERE i.customer_id = c.id AND i.currency_code = c.currency_code) AS Outstanding,
                   (SELECT COUNT(*) FROM invoices i
                     WHERE i.customer_id = c.id AND i.currency_code <> c.currency_code AND i.due_amount > 0) AS OtherCurrencyCount
            FROM customers c
            WHERE @Like IS NULL OR c.name LIKE @Like OR c.contact_name LIKE @Like OR c.email LIKE @Like
            ORDER BY c.name
            """,
            new { Like = like }, cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<Customer?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Customer>(new CommandDefinition(
            "SELECT * FROM customers WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<Customer?> FindByLegacyIdAsync(int legacyId, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Customer>(new CommandDefinition(
            "SELECT * FROM customers WHERE legacy_id = @Id LIMIT 1", new { Id = legacyId }, cancellationToken: cancellationToken));
    }

    public async Task<int> SaveAsync(CustomerEditModel model, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);

        var currency = await connection.QuerySingleOrDefaultAsync<CurrencyOption>(new CommandDefinition(
            "SELECT code, name, symbol, decimals FROM currencies WHERE code = @Code",
            new { Code = string.IsNullOrWhiteSpace(model.CurrencyCode) ? "INR" : model.CurrencyCode.Trim().ToUpperInvariant() },
            cancellationToken: cancellationToken))
            ?? throw new InvalidOperationException("Unknown currency: " + model.CurrencyCode);

        var entity = new Customer
        {
            Id = model.Id,
            CurrencyCode = currency.Code,
            CurrencySymbol = currency.Symbol,
            CurrencyDecimals = currency.Decimals,
            Name = model.Name.Trim(),
            ContactName = Clean(model.ContactName),
            Email = Clean(model.Email),
            Phone = Clean(model.Phone),
            BillingLine1 = Clean(model.BillingLine1),
            BillingLine2 = Clean(model.BillingLine2),
            BillingCity = Clean(model.BillingCity),
            BillingState = Clean(model.BillingState),
            BillingZip = Clean(model.BillingZip),
            BillingCountry = Clean(model.BillingCountry),
            ShippingLine1 = Clean(model.ShippingLine1),
            ShippingLine2 = Clean(model.ShippingLine2),
            ShippingCity = Clean(model.ShippingCity),
            ShippingState = Clean(model.ShippingState),
            ShippingZip = Clean(model.ShippingZip),
            ShippingCountry = Clean(model.ShippingCountry),
            Notes = Clean(model.Notes)
        };

        if (entity.Id == 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO customers (name, contact_name, email, phone,
                    billing_line1, billing_line2, billing_city, billing_state, billing_zip, billing_country,
                    shipping_line1, shipping_line2, shipping_city, shipping_state, shipping_zip, shipping_country,
                    notes, currency_code, currency_symbol, currency_decimals, created_at, updated_at)
                VALUES (@Name, @ContactName, @Email, @Phone,
                    @BillingLine1, @BillingLine2, @BillingCity, @BillingState, @BillingZip, @BillingCountry,
                    @ShippingLine1, @ShippingLine2, @ShippingCity, @ShippingState, @ShippingZip, @ShippingCountry,
                    @Notes, @CurrencyCode, @CurrencySymbol, @CurrencyDecimals, NOW(), NOW())
                """,
                entity, cancellationToken: cancellationToken));
            return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT LAST_INSERT_ID()", cancellationToken: cancellationToken));
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE customers SET name = @Name, contact_name = @ContactName, email = @Email, phone = @Phone,
                billing_line1 = @BillingLine1, billing_line2 = @BillingLine2, billing_city = @BillingCity,
                billing_state = @BillingState, billing_zip = @BillingZip, billing_country = @BillingCountry,
                shipping_line1 = @ShippingLine1, shipping_line2 = @ShippingLine2, shipping_city = @ShippingCity,
                shipping_state = @ShippingState, shipping_zip = @ShippingZip, shipping_country = @ShippingCountry,
                notes = @Notes,
                currency_code = @CurrencyCode, currency_symbol = @CurrencySymbol, currency_decimals = @CurrencyDecimals,
                updated_at = NOW()
            WHERE id = @Id
            """,
            entity, cancellationToken: cancellationToken));
        return entity.Id;
    }

    public async Task<(bool Ok, string? Error)> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var invoices = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COUNT(*) FROM invoices WHERE customer_id = @Id", new { Id = id }, cancellationToken: cancellationToken));
        if (invoices > 0)
        {
            return (false, "This customer has invoices. Delete or reassign those invoices first.");
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM customers WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));
        return (true, null);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class ItemService(Db db)
{
    public async Task<IReadOnlyList<Item>> ListAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var like = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%";
        var rows = await connection.QueryAsync<Item>(new CommandDefinition(
            "SELECT * FROM items WHERE @Like IS NULL OR name LIKE @Like ORDER BY name",
            new { Like = like }, cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<Item?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Item>(new CommandDefinition(
            "SELECT * FROM items WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<int> SaveAsync(ItemEditModel model, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var entity = new Item
        {
            Id = model.Id,
            Name = model.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
            Unit = string.IsNullOrWhiteSpace(model.Unit) ? null : model.Unit.Trim(),
            UnitPrice = model.UnitPrice
        };

        if (entity.Id == 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO items (name, description, unit, unit_price, created_at) VALUES (@Name, @Description, @Unit, @UnitPrice, NOW())",
                entity, cancellationToken: cancellationToken));
            return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT LAST_INSERT_ID()", cancellationToken: cancellationToken));
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE items SET name = @Name, description = @Description, unit = @Unit, unit_price = @UnitPrice WHERE id = @Id",
            entity, cancellationToken: cancellationToken));
        return entity.Id;
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM items WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));
    }
}
