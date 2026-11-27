using CraterNet.Web.Data;
using CraterNet.Web.Models;
using Dapper;

namespace CraterNet.Web.Services;

public sealed class CurrencyService(Db db)
{
    public async Task<IReadOnlyList<CurrencyOption>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<CurrencyOption>(new CommandDefinition(
            "SELECT code, name, symbol, decimals FROM currencies ORDER BY code",
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<CurrencyOption?> GetAsync(string code, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<CurrencyOption>(new CommandDefinition(
            "SELECT code, name, symbol, decimals FROM currencies WHERE code = @Code",
            new { Code = code }, cancellationToken: cancellationToken));
    }

    /// <summary>Currency codes that have at least one invoice, with their totals.</summary>
    public async Task<IReadOnlyList<CurrencyTotal>> TotalsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<CurrencyTotal>(new CommandDefinition(
            """
            SELECT i.currency_code AS Code, MAX(i.currency_symbol) AS Symbol, MAX(i.currency_decimals) AS Decimals,
                   SUM(i.total) AS Invoiced, SUM(i.paid_amount) AS Paid, SUM(i.due_amount) AS Due, COUNT(*) AS InvoiceCount,
                   SUM(CASE WHEN i.due_amount > 0 THEN 1 ELSE 0 END) AS OpenCount
            FROM invoices i
            GROUP BY i.currency_code
            ORDER BY Due DESC, Code
            """,
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task SaveAsync(CurrencyOption option, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO currencies (code, name, symbol, decimals) VALUES (@Code, @Name, @Symbol, @Decimals)
            ON DUPLICATE KEY UPDATE name = VALUES(name), symbol = VALUES(symbol), decimals = VALUES(decimals)
            """,
            new
            {
                Code = option.Code.Trim().ToUpperInvariant(),
                Name = string.IsNullOrWhiteSpace(option.Name) ? option.Code.Trim().ToUpperInvariant() : option.Name.Trim(),
                Symbol = option.Symbol,
                option.Decimals
            }, cancellationToken: cancellationToken));
    }
}

public sealed class CurrencyTotal
{
    public string Code { get; set; } = "INR";
    public string Symbol { get; set; } = "\u20B9";
    public int Decimals { get; set; } = 2;
    public decimal Invoiced { get; set; }
    public decimal Paid { get; set; }
    public decimal Due { get; set; }
    public int InvoiceCount { get; set; }
    public int OpenCount { get; set; }

    public CurrencyInfo ToInfo() => new(Code, Symbol, Decimals);
}
