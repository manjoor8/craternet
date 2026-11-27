using CraterNet.Web.Data;
using CraterNet.Web.Models;
using Dapper;

namespace CraterNet.Web.Services;

public sealed class PaymentService(Db db)
{
    public async Task<IReadOnlyList<Payment>> ListAsync(
        string? customer = null,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var customerLike = string.IsNullOrWhiteSpace(customer) ? null : $"%{customer.Trim()}%";

        var rows = await connection.QueryAsync<Payment>(new CommandDefinition(
            """
            SELECT p.*, c.name AS CustomerName, i.invoice_number AS InvoiceNumber,
                   COALESCE(i.currency_code, 'INR') AS CurrencyCode,
                   COALESCE(i.currency_symbol, '₹') AS CurrencySymbol,
                   COALESCE(i.currency_decimals, 2) AS CurrencyDecimals
            FROM payments p
            LEFT JOIN customers c ON c.id = p.customer_id
            LEFT JOIN invoices i ON i.id = p.invoice_id
            WHERE (@From IS NULL OR p.payment_date >= @From)
              AND (@To IS NULL OR p.payment_date <= @To)
              AND (@CustomerLike IS NULL OR c.name LIKE @CustomerLike)
            ORDER BY p.payment_date DESC, p.id DESC
            """,
            new { From = from?.Date, To = to?.Date, CustomerLike = customerLike },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<string>> MethodsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT name FROM payment_methods ORDER BY id", cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<int> AddAsync(int invoiceId, DateTime paymentDate, decimal amount, string? method, string? notes, CancellationToken cancellationToken = default)
    {
        if (amount <= 0) throw new InvalidOperationException("Payment amount must be greater than zero.");

        await using var connection = await db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var invoice = await connection.QuerySingleOrDefaultAsync<Invoice>(new CommandDefinition(
            "SELECT * FROM invoices WHERE id = @Id FOR UPDATE", new { Id = invoiceId },
            transaction, cancellationToken: cancellationToken))
            ?? throw new InvalidOperationException("Invoice not found.");

        var number = await NextNumberAsync(connection, transaction, cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO payments (payment_number, payment_date, invoice_id, customer_id, amount, method, notes, created_at)
            VALUES (@PaymentNumber, @PaymentDate, @InvoiceId, @CustomerId, @Amount, @Method, @Notes, NOW())
            """,
            new
            {
                PaymentNumber = number,
                PaymentDate = paymentDate.Date,
                InvoiceId = invoiceId,
                invoice.CustomerId,
                Amount = amount,
                Method = string.IsNullOrWhiteSpace(method) ? null : method.Trim(),
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
            }, transaction, cancellationToken: cancellationToken));

        var id = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT LAST_INSERT_ID()", transaction: transaction, cancellationToken: cancellationToken));

        await RecalculateAsync(connection, transaction, invoiceId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return id;
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var invoiceId = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            "SELECT invoice_id FROM payments WHERE id = @Id", new { Id = id },
            transaction, cancellationToken: cancellationToken));

        var affected = await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM payments WHERE id = @Id", new { Id = id }, transaction, cancellationToken: cancellationToken));

        if (invoiceId is > 0)
        {
            await RecalculateAsync(connection, transaction, invoiceId.Value, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return affected > 0;
    }

    public static async Task RecalculateAsync(MySqlConnector.MySqlConnection connection, MySqlConnector.MySqlTransaction transaction, int invoiceId, CancellationToken cancellationToken = default)
    {
        var paid = await connection.ExecuteScalarAsync<decimal>(new CommandDefinition(
            "SELECT COALESCE(SUM(amount), 0) FROM payments WHERE invoice_id = @Id", new { Id = invoiceId },
            transaction, cancellationToken: cancellationToken));

        var total = await connection.ExecuteScalarAsync<decimal>(new CommandDefinition(
            "SELECT total FROM invoices WHERE id = @Id", new { Id = invoiceId },
            transaction, cancellationToken: cancellationToken));

        var due = total - paid;
        if (due < 0) due = 0;

        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE invoices SET paid_amount = @Paid, due_amount = @Due, updated_at = NOW() WHERE id = @Id",
            new { Paid = paid, Due = due, Id = invoiceId }, transaction, cancellationToken: cancellationToken));
    }

    private static async Task<string> NextNumberAsync(MySqlConnector.MySqlConnection connection, MySqlConnector.MySqlTransaction transaction, CancellationToken cancellationToken)
    {
        var max = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COALESCE(MAX(CAST(SUBSTRING_INDEX(payment_number, '-', -1) AS UNSIGNED)), 0) FROM payments",
            transaction: transaction, cancellationToken: cancellationToken));
        return $"PAY-{(max + 1):000000}";
    }
}
