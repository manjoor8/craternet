using CraterNet.Web.Data;
using CraterNet.Web.Models;
using Dapper;

namespace CraterNet.Web.Services;

public sealed class CompanyService(Db db)
{
    public async Task<Company> GetAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var company = await connection.QuerySingleOrDefaultAsync<Company>(
            new CommandDefinition("SELECT * FROM companies ORDER BY id LIMIT 1", cancellationToken: cancellationToken));
        return company ?? new Company();
    }

    public async Task SaveAsync(Company company, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE companies SET
                name = @Name,
                email = @Email,
                phone = @Phone,
                address_line1 = @AddressLine1,
                address_line2 = @AddressLine2,
                city = @City,
                state = @State,
                zip = @Zip,
                country = @Country,
                tax_id = @TaxId,
                currency_code = @CurrencyCode,
                currency_symbol = @CurrencySymbol,
                currency_decimals = @CurrencyDecimals,
                invoice_prefix = @InvoicePrefix,
                invoice_next_sequence = @InvoiceNextSequence,
                default_notes = @DefaultNotes,
                tax_label = @TaxLabel,
                updated_at = NOW()
            WHERE id = @Id
            """,
            company, cancellationToken: cancellationToken));
    }
}
