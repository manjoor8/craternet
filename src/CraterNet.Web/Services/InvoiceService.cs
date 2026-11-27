using CraterNet.Web.Data;
using CraterNet.Web.Models;
using Dapper;

namespace CraterNet.Web.Services;

public sealed class InvoiceService(Db db)
{
    private static readonly string[] AllowedStatuses = ["Draft", "Sent", "Completed"];

    public async Task<IReadOnlyList<Invoice>> ListAsync(string? search, string? status, string? currency = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var like = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%";
        var rows = await connection.QueryAsync<Invoice>(new CommandDefinition(
            """
            SELECT i.*, c.name AS CustomerName, c.email AS CustomerEmail
            FROM invoices i
            JOIN customers c ON c.id = i.customer_id
            WHERE (@Like IS NULL OR i.invoice_number LIKE @Like OR c.name LIKE @Like OR i.reference_number LIKE @Like)
              AND (@Status IS NULL OR i.status = @Status)
              AND (@Currency IS NULL OR i.currency_code = @Currency)
            ORDER BY i.invoice_date DESC, i.id DESC
            """,
            new
            {
                Like = like,
                Status = string.IsNullOrWhiteSpace(status) ? null : status,
                Currency = string.IsNullOrWhiteSpace(currency) ? null : currency
            },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Invoice>> ListOutstandingAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Invoice>(new CommandDefinition(
            """
            SELECT i.*, c.name AS CustomerName, c.email AS CustomerEmail
            FROM invoices i
            JOIN customers c ON c.id = i.customer_id
            WHERE i.due_amount > 0
            ORDER BY i.due_date, i.invoice_number
            """,
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<Invoice?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var invoice = await connection.QuerySingleOrDefaultAsync<Invoice>(new CommandDefinition(
            """
            SELECT i.*, c.name AS CustomerName, c.email AS CustomerEmail
            FROM invoices i
            JOIN customers c ON c.id = i.customer_id
            WHERE i.id = @Id
            """,
            new { Id = id }, cancellationToken: cancellationToken));
        if (invoice is null) return null;

        invoice.Lines = (await connection.QueryAsync<InvoiceLine>(new CommandDefinition(
            "SELECT * FROM invoice_lines WHERE invoice_id = @Id ORDER BY sort_order, id",
            new { Id = id }, cancellationToken: cancellationToken))).ToList();

        invoice.Payments = (await connection.QueryAsync<Payment>(new CommandDefinition(
            "SELECT * FROM payments WHERE invoice_id = @Id ORDER BY payment_date, id",
            new { Id = id }, cancellationToken: cancellationToken))).ToList();

        return invoice;
    }

    public async Task<string> PeekNextNumberAsync(DateTime date, CancellationToken cancellationToken = default)    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var company = await connection.QuerySingleOrDefaultAsync<CompanySequence>(new CommandDefinition(
            "SELECT id AS Id, invoice_prefix AS InvoicePrefix, invoice_next_sequence AS InvoiceNextSequence FROM companies ORDER BY id LIMIT 1",
            cancellationToken: cancellationToken));
        return company is null
            ? InvoiceMath.FormatNumber("INV", date, 1)
            : InvoiceMath.FormatNumber(company.InvoicePrefix, date, company.InvoiceNextSequence);
    }

    public async Task<int> SaveAsync(InvoiceEditModel model, CancellationToken cancellationToken = default)
    {
        var lines = model.Lines
            .Where(line => !string.IsNullOrWhiteSpace(line.Name))
            .Select((line, index) => new InvoiceLine
            {
                Id = line.Id,
                Name = line.Name!.Trim(),
                Description = Clean(line.Description),
                Unit = Clean(line.Unit),
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                DiscountPercent = Math.Clamp(line.DiscountPercent, 0m, 100m),
                TaxPercent = Math.Clamp(line.TaxPercent, 0m, 100m),
                SortOrder = index,
                ItemId = line.ItemId
            })
            .ToList();

        if (lines.Count == 0)
        {
            throw new InvalidOperationException("Add at least one line item with a name.");
        }

        var status = AllowedStatuses.FirstOrDefault(s => string.Equals(s, model.Status, StringComparison.OrdinalIgnoreCase)) ?? "Draft";
        var discountType = model.DiscountType == "percent" ? "percent" : "fixed";
        var totals = InvoiceMath.Compute(lines, discountType, model.DiscountValue);

        await using var connection = await db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var currency = await connection.QuerySingleOrDefaultAsync<CurrencyOption>(new CommandDefinition(
            "SELECT code, name, symbol, decimals FROM currencies WHERE code = @Code",
            new { Code = string.IsNullOrWhiteSpace(model.CurrencyCode) ? "INR" : model.CurrencyCode.Trim().ToUpperInvariant() },
            transaction, cancellationToken: cancellationToken))
            ?? throw new InvalidOperationException("Unknown currency: " + model.CurrencyCode);

        var sequence = await connection.QuerySingleAsync<CompanySequence>(new CommandDefinition(
            "SELECT id AS Id, invoice_prefix AS InvoicePrefix, invoice_next_sequence AS InvoiceNextSequence FROM companies ORDER BY id LIMIT 1 FOR UPDATE",
            transaction: transaction, cancellationToken: cancellationToken));

        var id = model.Id;
        string number;
        decimal paid;

        if (id == 0)
        {
            var autoNumber = string.IsNullOrWhiteSpace(model.InvoiceNumber);
            number = autoNumber
                ? InvoiceMath.FormatNumber(sequence.InvoicePrefix, model.InvoiceDate, sequence.InvoiceNextSequence)
                : model.InvoiceNumber!.Trim();

            var duplicate = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT COUNT(*) FROM invoices WHERE invoice_number = @Number", new { Number = number },
                transaction, cancellationToken: cancellationToken));
            if (duplicate > 0)
            {
                throw new InvalidOperationException($"Invoice number '{number}' is already in use.");
            }

            if (autoNumber)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE companies SET invoice_next_sequence = invoice_next_sequence + 1 WHERE id = @Id",
                    new { sequence.Id }, transaction, cancellationToken: cancellationToken));
            }

            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO invoices (invoice_number, invoice_date, due_date, reference_number, status, customer_id,
                    currency_code, currency_symbol, currency_decimals,
                    sub_total, discount_amount, discount_type, discount_value, tax_amount, total, paid_amount, due_amount, notes,
                    created_at, updated_at)
                VALUES (@InvoiceNumber, @InvoiceDate, @DueDate, @ReferenceNumber, @Status, @CustomerId,
                    @CurrencyCode, @CurrencySymbol, @CurrencyDecimals,
                    @SubTotal, @DiscountAmount, @DiscountType, @DiscountValue, @TaxAmount, @Total, 0, @Total, @Notes, NOW(), NOW())
                """,
                new
                {
                    InvoiceNumber = number,
                    InvoiceDate = model.InvoiceDate.Date,
                    DueDate = model.DueDate.Date,
                    ReferenceNumber = Clean(model.ReferenceNumber),
                    Status = status,
                    model.CustomerId,
                    CurrencyCode = currency.Code,
                    CurrencySymbol = currency.Symbol,
                    CurrencyDecimals = currency.Decimals,
                    SubTotal = totals.SubTotal,
                    DiscountAmount = totals.Discount,
                    DiscountType = discountType,
                    DiscountValue = model.DiscountValue,
                    TaxAmount = totals.Tax,
                    Total = totals.Total,
                    Notes = Clean(model.Notes)
                }, transaction, cancellationToken: cancellationToken));

            id = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT LAST_INSERT_ID()", transaction: transaction, cancellationToken: cancellationToken));
            paid = 0m;
        }
        else
        {
            var current = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
                "SELECT invoice_number FROM invoices WHERE id = @Id", new { Id = id },
                transaction, cancellationToken: cancellationToken))
                ?? throw new InvalidOperationException("Invoice not found.");

            number = string.IsNullOrWhiteSpace(model.InvoiceNumber) ? current : model.InvoiceNumber!.Trim();

            var duplicate = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT COUNT(*) FROM invoices WHERE invoice_number = @Number AND id <> @Id",
                new { Number = number, Id = id }, transaction, cancellationToken: cancellationToken));
            if (duplicate > 0)
            {
                throw new InvalidOperationException($"Invoice number '{number}' is already in use.");
            }

            paid = await connection.ExecuteScalarAsync<decimal>(new CommandDefinition(
                "SELECT COALESCE(SUM(amount), 0) FROM payments WHERE invoice_id = @Id", new { Id = id },
                transaction, cancellationToken: cancellationToken));

            await connection.ExecuteAsync(new CommandDefinition(
                """
                UPDATE invoices SET
                    invoice_number = @InvoiceNumber, invoice_date = @InvoiceDate, due_date = @DueDate,
                    reference_number = @ReferenceNumber, status = @Status, customer_id = @CustomerId,
                    currency_code = @CurrencyCode, currency_symbol = @CurrencySymbol, currency_decimals = @CurrencyDecimals,
                    sub_total = @SubTotal, discount_amount = @DiscountAmount,
                    discount_type = @DiscountType, discount_value = @DiscountValue, tax_amount = @TaxAmount,
                    total = @Total, paid_amount = @PaidAmount, due_amount = @DueAmount,
                    notes = @Notes, updated_at = NOW()
                WHERE id = @Id
                """,
                new
                {
                    Id = id,
                    InvoiceNumber = number,
                    InvoiceDate = model.InvoiceDate.Date,
                    DueDate = model.DueDate.Date,
                    ReferenceNumber = Clean(model.ReferenceNumber),
                    Status = status,
                    model.CustomerId,
                    CurrencyCode = currency.Code,
                    CurrencySymbol = currency.Symbol,
                    CurrencyDecimals = currency.Decimals,
                    SubTotal = totals.SubTotal,
                    DiscountAmount = totals.Discount,
                    DiscountType = discountType,
                    DiscountValue = model.DiscountValue,
                    TaxAmount = totals.Tax,
                    Total = totals.Total,
                    PaidAmount = paid,
                    DueAmount = totals.Total - paid,
                    Notes = Clean(model.Notes)
                }, transaction, cancellationToken: cancellationToken));
        }

        if (model.Id == 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE invoices SET paid_amount = @Paid, due_amount = @Due WHERE id = @Id",
                new { Paid = paid, Due = totals.Total - paid, Id = id }, transaction, cancellationToken: cancellationToken));
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM invoice_lines WHERE invoice_id = @Id", new { Id = id },
            transaction, cancellationToken: cancellationToken));

        foreach (var line in lines)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO invoice_lines (invoice_id, name, description, unit, quantity, unit_price,
                    discount_percent, tax_percent, line_total, sort_order, item_id)
                VALUES (@InvoiceId, @Name, @Description, @Unit, @Quantity, @UnitPrice,
                    @DiscountPercent, @TaxPercent, @LineTotal, @SortOrder, @ItemId)
                """,
                new
                {
                    InvoiceId = id,
                    line.Name,
                    line.Description,
                    line.Unit,
                    line.Quantity,
                    line.UnitPrice,
                    line.DiscountPercent,
                    line.TaxPercent,
                    line.LineTotal,
                    line.SortOrder,
                    line.ItemId
                }, transaction, cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
        return id;
    }

    /// <summary>
    /// Creates a draft copy of an invoice: same customer, currency, lines, discount and notes,
    /// dated today with the original payment term. Number and payments are not copied.
    /// </summary>
    public async Task<int> CloneAsync(int id, CancellationToken cancellationToken = default)
    {
        var source = await GetAsync(id, cancellationToken)
            ?? throw new InvalidOperationException("Invoice not found.");

        var term = source.DueDate.Date - source.InvoiceDate.Date;
        if (term < TimeSpan.Zero) term = TimeSpan.Zero;

        var model = new InvoiceEditModel
        {
            InvoiceNumber = null,
            InvoiceDate = DateTime.Today,
            DueDate = DateTime.Today.AddDays(term.Days),
            ReferenceNumber = null,
            Status = "Draft",
            CustomerId = source.CustomerId,
            CurrencyCode = source.CurrencyCode,
            Notes = source.Notes,
            DiscountType = source.DiscountType,
            DiscountValue = source.DiscountValue,
            Lines = source.Lines.Select(line => new InvoiceLineEditModel
            {
                Name = line.Name,
                Description = line.Description,
                Unit = line.Unit,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                DiscountPercent = line.DiscountPercent,
                TaxPercent = line.TaxPercent,
                ItemId = line.ItemId
            }).ToList()
        };

        return await SaveAsync(model, cancellationToken);
    }

    /// <summary>Changes just the workflow status (Draft / Sent / Completed) without touching amounts.</summary>
    public async Task<string> SetStatusAsync(int id, string status, CancellationToken cancellationToken = default)
    {
        var normalized = AllowedStatuses.FirstOrDefault(s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase)) ?? "Draft";

        await using var connection = await db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE invoices SET status = @Status, updated_at = NOW() WHERE id = @Id",
            new { Status = normalized, Id = id }, cancellationToken: cancellationToken));

        return normalized;
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM invoices WHERE id = @Id", new { Id = id }, cancellationToken: cancellationToken));
        return affected > 0;
    }

    /// <summary>Invoiced and collected totals per month, zero-filled for silent months, oldest first.</summary>
    public async Task<IReadOnlyList<MonthlyPoint>> MonthlySeriesAsync(int months, string currencyCode, CancellationToken cancellationToken = default)
    {
        var end = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var start = end.AddMonths(-(months - 1));

        await using var connection = await db.OpenAsync(cancellationToken);

        var invoiced = (await connection.QueryAsync<MonthAmount>(new CommandDefinition(
            """
            SELECT CAST(DATE_FORMAT(invoice_date, '%Y-%m-01') AS DATE) AS Month, SUM(total) AS Amount
            FROM invoices
            WHERE invoice_date >= @Start AND currency_code = @Currency
            GROUP BY Month
            """,
            new { Start = start, Currency = currencyCode }, cancellationToken: cancellationToken)))
            .ToDictionary(row => row.Month, row => row.Amount);

        var collected = (await connection.QueryAsync<MonthAmount>(new CommandDefinition(
            """
            SELECT CAST(DATE_FORMAT(p.payment_date, '%Y-%m-01') AS DATE) AS Month, SUM(p.amount) AS Amount
            FROM payments p
            JOIN invoices i ON i.id = p.invoice_id
            WHERE p.payment_date >= @Start AND i.currency_code = @Currency
            GROUP BY Month
            """,
            new { Start = start, Currency = currencyCode }, cancellationToken: cancellationToken)))
            .ToDictionary(row => row.Month, row => row.Amount);

        var points = new List<MonthlyPoint>(months);
        for (var index = 0; index < months; index++)
        {
            var month = start.AddMonths(index);
            points.Add(new MonthlyPoint(month, invoiced.GetValueOrDefault(month), collected.GetValueOrDefault(month)));
        }

        return points;
    }

    /// <summary>Outstanding money split into receivable-age buckets.</summary>
    public async Task<IReadOnlyList<AgingBucket>> AgingAsync(string currencyCode, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);

        var row = await connection.QuerySingleAsync<AgingRow>(new CommandDefinition(
            """
            SELECT
                COALESCE(SUM(CASE WHEN due_date >= CURDATE() THEN due_amount END), 0) AS NotDue,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) <= 30 THEN due_amount END), 0) AS Days1To30,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) BETWEEN 31 AND 60 THEN due_amount END), 0) AS Days31To60,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) BETWEEN 61 AND 90 THEN due_amount END), 0) AS Days61To90,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) > 90 THEN due_amount END), 0) AS DaysOver90,
                COALESCE(SUM(CASE WHEN due_date >= CURDATE() THEN 1 ELSE 0 END), 0) AS NotDueCount,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) <= 30 THEN 1 ELSE 0 END), 0) AS Days1To30Count,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) BETWEEN 31 AND 60 THEN 1 ELSE 0 END), 0) AS Days31To60Count,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) BETWEEN 61 AND 90 THEN 1 ELSE 0 END), 0) AS Days61To90Count,
                COALESCE(SUM(CASE WHEN due_date < CURDATE() AND DATEDIFF(CURDATE(), due_date) > 90 THEN 1 ELSE 0 END), 0) AS DaysOver90Count
            FROM invoices
            WHERE due_amount > 0 AND currency_code = @Currency
            """,
            new { Currency = currencyCode }, cancellationToken: cancellationToken));

        return
        [
            new AgingBucket("Not yet due", row.NotDue, row.NotDueCount, false),
            new AgingBucket("1–30 days", row.Days1To30, row.Days1To30Count, false),
            new AgingBucket("31–60 days", row.Days31To60, row.Days31To60Count, false),
            new AgingBucket("61–90 days", row.Days61To90, row.Days61To90Count, false),
            new AgingBucket("90+ days", row.DaysOver90, row.DaysOver90Count, true)
        ];
    }

    /// <summary>Customers holding the largest unpaid balances, biggest first.</summary>
    public async Task<IReadOnlyList<CustomerDue>> TopOutstandingAsync(int take, string currencyCode, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<CustomerDue>(new CommandDefinition(
            """
            SELECT c.id AS CustomerId, c.name AS Name, SUM(i.due_amount) AS Due, COUNT(*) AS InvoiceCount
            FROM invoices i
            JOIN customers c ON c.id = i.customer_id
            WHERE i.due_amount > 0 AND i.currency_code = @Currency
            GROUP BY c.id, c.name
            ORDER BY Due DESC
            LIMIT @Take
            """,
            new { Take = take, Currency = currencyCode }, cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<DashboardStats> StatsAsync(string currencyCode, CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        return await connection.QuerySingleAsync<DashboardStats>(new CommandDefinition(
            """
            SELECT
                (SELECT COUNT(*) FROM invoices WHERE currency_code = @Currency) AS InvoiceCount,
                (SELECT COUNT(*) FROM customers) AS CustomerCount,
                (SELECT COUNT(*) FROM items) AS ItemCount,
                (SELECT COALESCE(SUM(total), 0) FROM invoices WHERE currency_code = @Currency) AS TotalInvoiced,
                (SELECT COALESCE(SUM(paid_amount), 0) FROM invoices WHERE currency_code = @Currency) AS TotalPaid,
                (SELECT COALESCE(SUM(due_amount), 0) FROM invoices WHERE currency_code = @Currency) AS TotalDue,
                (SELECT COUNT(*) FROM invoices WHERE due_amount > 0 AND due_date < CURDATE() AND status <> 'Draft' AND currency_code = @Currency) AS OverdueCount
            """,
            new { Currency = currencyCode }, cancellationToken: cancellationToken));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class CompanySequence
    {
        public int Id { get; set; }
        public string InvoicePrefix { get; set; } = "INV";
        public int InvoiceNextSequence { get; set; } = 1;
    }

    private sealed class MonthAmount
    {
        public DateTime Month { get; set; }
        public decimal Amount { get; set; }
    }

    private sealed class AgingRow
    {
        public decimal NotDue { get; set; }
        public decimal Days1To30 { get; set; }
        public decimal Days31To60 { get; set; }
        public decimal Days61To90 { get; set; }
        public decimal DaysOver90 { get; set; }
        public int NotDueCount { get; set; }
        public int Days1To30Count { get; set; }
        public int Days31To60Count { get; set; }
        public int Days61To90Count { get; set; }
        public int DaysOver90Count { get; set; }
    }
}

/// <summary>One month of billing and collection activity.</summary>
public sealed record MonthlyPoint(DateTime Month, decimal Invoiced, decimal Collected);

/// <summary>Money still due, grouped by how long it has been outstanding.</summary>
public sealed record AgingBucket(string Label, decimal Amount, int InvoiceCount, bool IsOldest);

/// <summary>A customer's total unpaid balance.</summary>
public sealed class CustomerDue
{
    public int CustomerId { get; set; }
    public string Name { get; set; } = "";
    public decimal Due { get; set; }
    public int InvoiceCount { get; set; }
}

public sealed class DashboardStats
{
    public int InvoiceCount { get; set; }
    public int CustomerCount { get; set; }
    public int ItemCount { get; set; }
    public decimal TotalInvoiced { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal TotalDue { get; set; }
    public int OverdueCount { get; set; }
}
