using System.Net;
using System.Text.RegularExpressions;
using CraterNet.Web.Data;
using Dapper;
using MySqlConnector;

namespace CraterNet.Web.Services;

/// <summary>
/// Restores a Crater (Laravel) MariaDB dump into a scratch database and copies the
/// invoices, customers, catalogue, payments and company profile into this app's schema.
/// </summary>
public sealed class LegacyImporter(Db db, ILogger<LegacyImporter> logger)
{
    public const string LegacyDatabase = "crater_legacy";

    private static readonly Dictionary<string, string> KnownSymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["INR"] = "\u20B9", ["USD"] = "$", ["EUR"] = "\u20AC", ["GBP"] = "\u00A3", ["AED"] = "AED ",
        ["CAD"] = "C$", ["AUD"] = "A$", ["SGD"] = "S$", ["JPY"] = "\u00A5", ["CNY"] = "CNY ",
        ["SAR"] = "SAR ", ["QAR"] = "QAR ", ["KWD"] = "KWD ", ["OMR"] = "OMR ", ["BHD"] = "BHD ",
        ["PKR"] = "Rs ", ["BDT"] = "\u09F3", ["LKR"] = "Rs ", ["NPR"] = "Rs ", ["CHF"] = "CHF ",
        ["ZAR"] = "R", ["NZD"] = "NZ$", ["MYR"] = "RM ", ["THB"] = "\u0E3F", ["IDR"] = "Rp ",
        ["PHP"] = "\u20B1", ["VND"] = "\u20AB", ["KRW"] = "\u20A9", ["RUB"] = "\u20BD", ["TRY"] = "\u20BA",
        ["BRL"] = "R$", ["MXN"] = "MX$", ["ARS"] = "AR$", ["EGP"] = "E\u00A3", ["NGN"] = "\u20A6",
        ["KES"] = "KSh ", ["TZS"] = "TSh ", ["UGX"] = "USh ", ["GHS"] = "\u20B5", ["SEK"] = "kr ",
        ["NOK"] = "kr ", ["DKK"] = "kr ", ["PLN"] = "z\u0142 ", ["CZK"] = "K\u010D ", ["HUF"] = "Ft ",
        ["RON"] = "RON ", ["BGN"] = "BGN ", ["HRK"] = "kn ", ["RSD"] = "RSD ", ["UAH"] = "\u20B4",
        ["ILS"] = "\u20AA", ["TWD"] = "NT$", ["HKD"] = "HK$", ["MOP"] = "MOP$", ["DOP"] = "RD$",
        ["CLP"] = "CL$", ["COP"] = "CO$", ["PEN"] = "S/", ["MAD"] = "DH ", ["TND"] = "TND ",
        ["MZN"] = "MT ", ["NAD"] = "N$", ["XOF"] = "CFA ", ["XCD"] = "EC$", ["TTD"] = "TT$",
        ["AWG"] = "Afl. ", ["ANG"] = "NA\u0192", ["CRC"] = "\u20A1", ["GTQ"] = "Q", ["UYU"] = "$U",
        ["MVR"] = "Rf ", ["IQD"] = "IQD ", ["KGS"] = "KGS ", ["RWF"] = "RF "
    };

    public sealed class Result
    {
        public int Customers { get; set; }
        public int Items { get; set; }
        public int Invoices { get; set; }
        public int InvoiceLines { get; set; }
        public int Payments { get; set; }
        public int Skipped { get; set; }
        public string? CompanyName { get; set; }
        public string? CreatedLoginFor { get; set; }
        public List<string> Warnings { get; } = new();

        public override string ToString() =>
            $"customers={Customers}, items={Items}, invoices={Invoices}, lines={InvoiceLines}, payments={Payments}, skipped={Skipped}";
    }

    public async Task<Result> ImportAsync(string sqlFilePath, bool replaceExisting, Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(sqlFilePath))
        {
            throw new FileNotFoundException($"Backup file not found: {sqlFilePath}", sqlFilePath);
        }

        log?.Invoke($"Reading {sqlFilePath} ({new FileInfo(sqlFilePath).Length / 1024:N0} KB)");
        var sql = await File.ReadAllTextAsync(sqlFilePath, cancellationToken);

        await RestoreLegacyDatabaseAsync(sql, log, cancellationToken);
        return await MigrateAsync(replaceExisting, log, cancellationToken);
    }

    private async Task RestoreLegacyDatabaseAsync(string sql, Action<string>? log, CancellationToken cancellationToken)
    {
        var builder = db.Builder();
        builder.Database = string.Empty;
        builder.AllowUserVariables = true;
        builder.ConvertZeroDateTime = true;
        builder.DefaultCommandTimeout = 120;

        await using (var server = new MySqlConnection(builder.ConnectionString))
        {
            await server.OpenAsync(cancellationToken);
            await server.ExecuteAsync(new CommandDefinition($"DROP DATABASE IF EXISTS `{LegacyDatabase}`", cancellationToken: cancellationToken));
            await server.ExecuteAsync(new CommandDefinition(
                $"CREATE DATABASE `{LegacyDatabase}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci",
                cancellationToken: cancellationToken));
        }

        builder.Database = LegacyDatabase;
        await using var connection = new MySqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition("SET FOREIGN_KEY_CHECKS = 0", cancellationToken: cancellationToken));

        var executed = 0;
        foreach (var statement in SqlScript.SplitStatements(sql))
        {
            if (!SqlScript.ShouldExecute(statement)) continue;

            try
            {
                await connection.ExecuteAsync(new CommandDefinition(statement, commandTimeout: 120, cancellationToken: cancellationToken));
                executed++;
            }
            catch (MySqlException ex)
            {
                throw new InvalidOperationException(
                    $"Could not restore the backup. Failing statement starts with: {Truncate(statement, 160)}", ex);
            }
        }

        await connection.ExecuteAsync(new CommandDefinition("SET FOREIGN_KEY_CHECKS = 1", cancellationToken: cancellationToken));
        log?.Invoke($"Restored {executed} SQL statements into `{LegacyDatabase}`");
    }

    private async Task<Result> MigrateAsync(bool replaceExisting, Action<string>? log, CancellationToken cancellationToken)
    {
        var result = new Result();
        var builder = db.Builder();
        builder.Database = LegacyDatabase;
        builder.ConvertZeroDateTime = true;

        await using var legacy = new MySqlConnection(builder.ConnectionString);
        await legacy.OpenAsync(cancellationToken);

        var settings = (await legacy.QueryAsync<LegacySettingRow>(new CommandDefinition(
                "SELECT `option` AS Name, `value` AS Value FROM company_settings", cancellationToken: cancellationToken)))
            .Where(row => !string.IsNullOrWhiteSpace(row.Name))
            .GroupBy(row => row.Name!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        var legacyCompany = await legacy.QuerySingleOrDefaultAsync<LegacyCompanyRow>(new CommandDefinition(
            "SELECT id AS Id, name AS Name FROM companies ORDER BY id LIMIT 1", cancellationToken: cancellationToken));

        var companyId = legacyCompany?.Id ?? 1;
        var companyAddress = await legacy.QuerySingleOrDefaultAsync<LegacyAddressRow>(new CommandDefinition(
            """
            SELECT a.user_id AS UserId, a.type AS Type, a.address_street_1 AS Line1, a.address_street_2 AS Line2,
                   a.city AS City, a.state AS State, a.zip AS Zip, co.name AS Country
            FROM addresses a LEFT JOIN countries co ON co.id = a.country_id
            WHERE a.company_id = @CompanyId AND a.user_id IS NULL
            ORDER BY a.id LIMIT 1
            """,
            new { CompanyId = companyId }, cancellationToken: cancellationToken));

        var currencyId = settings.TryGetValue("currency", out var currencySetting) && int.TryParse(currencySetting, out var parsedCurrency)
            ? parsedCurrency
            : 12;
        var currency = await legacy.QuerySingleOrDefaultAsync<LegacyCurrencyRow>(new CommandDefinition(
            "SELECT code AS Code, symbol AS Symbol, `precision` AS Decimals FROM currencies WHERE id = @Id",
            new { Id = currencyId }, cancellationToken: cancellationToken));

        var currencyCode = string.IsNullOrWhiteSpace(currency?.Code) ? "INR" : currency!.Code!.Trim();
        var currencySymbol = ResolveSymbol(currencyCode, currency?.Symbol);
        var currencyDecimals = currency?.Decimals ?? 2;

        var legacyCurrencies = (await legacy.QueryAsync<LegacyCurrencyRow>(new CommandDefinition(
                "SELECT id AS Id, code AS Code, symbol AS Symbol, `precision` AS Decimals FROM currencies",
                cancellationToken: cancellationToken)))
            .Where(row => !string.IsNullOrWhiteSpace(row.Code))
            .GroupBy(row => row.Id)
            .ToDictionary(group => group.Key, group => group.First());

        var currenciesByCode = legacyCurrencies.Values
            .GroupBy(row => row.Code!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        (string Code, string Symbol, int Decimals) ResolveCurrency(int? currencyId, string? preferCode = null)
        {
            if (!string.IsNullOrWhiteSpace(preferCode) && currenciesByCode.TryGetValue(preferCode.Trim(), out var preferred))
            {
                var preferredCode = preferred.Code!.Trim().ToUpperInvariant();
                return (preferredCode, ResolveSymbol(preferredCode, preferred.Symbol), preferred.Decimals);
            }

            if (currencyId is not null && legacyCurrencies.TryGetValue(currencyId.Value, out var byId) && !string.IsNullOrWhiteSpace(byId.Code))
            {
                var byIdCode = byId.Code.Trim().ToUpperInvariant();
                return (byIdCode, ResolveSymbol(byIdCode, byId.Symbol), byId.Decimals);
            }

            return (currencyCode, currencySymbol, currencyDecimals);
        }

        var usedCurrencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { currencyCode };
        var customerCurrencies = new Dictionary<int, (string Code, string Symbol, int Decimals)>();

        var invoicePrefix = settings.GetValueOrDefault("invoice_prefix") is { Length: > 0 } prefix ? prefix : "INV";
        var companyName = ExtractHeading(settings.GetValueOrDefault("invoice_company_address_format"))
                          ?? legacyCompany?.Name
                          ?? "My Company";

        var defaultNotes = await legacy.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT notes FROM notes WHERE type = 'Invoice' ORDER BY id LIMIT 1", cancellationToken: cancellationToken));

        var users = (await legacy.QueryAsync<LegacyUserRow>(new CommandDefinition(
            """
            SELECT id AS LegacyId, name AS Name, contact_name AS ContactName, email AS Email, phone AS Phone,
                   currency_id AS CurrencyId, created_at AS CreatedAt
            FROM users WHERE role = 'customer' ORDER BY id
            """, cancellationToken: cancellationToken))).ToList();

        var addresses = (await legacy.QueryAsync<LegacyAddressRow>(new CommandDefinition(
            """
            SELECT a.user_id AS UserId, a.type AS Type, a.address_street_1 AS Line1, a.address_street_2 AS Line2,
                   a.city AS City, a.state AS State, a.zip AS Zip, co.name AS Country
            FROM addresses a LEFT JOIN countries co ON co.id = a.country_id
            WHERE a.user_id IS NOT NULL
            """, cancellationToken: cancellationToken))).ToList();

        var items = (await legacy.QueryAsync<LegacyItemRow>(new CommandDefinition(
            """
            SELECT id AS LegacyId, name AS Name, description AS Description, unit AS Unit,
                   price AS PriceCents, created_at AS CreatedAt
            FROM items ORDER BY id
            """, cancellationToken: cancellationToken))).ToList();

        var invoices = (await legacy.QueryAsync<LegacyInvoiceRow>(new CommandDefinition(
            """
            SELECT id AS LegacyId, invoice_date AS InvoiceDate, due_date AS DueDate, invoice_number AS InvoiceNumber,
                   reference_number AS ReferenceNumber, status AS Status, notes AS Notes,
                   discount_type AS DiscountType, discount AS DiscountTypeValue,
                   sub_total AS SubTotalCents, discount_val AS DiscountCents, tax AS TaxCents,
                   total AS TotalCents, due_amount AS DueCents, user_id AS CustomerLegacyId,
                   created_at AS CreatedAt, updated_at AS UpdatedAt
            FROM invoices ORDER BY id
            """, cancellationToken: cancellationToken))).ToList();

        var lines = (await legacy.QueryAsync<LegacyLineRow>(new CommandDefinition(
            """
            SELECT id AS LegacyId, invoice_id AS InvoiceLegacyId, name AS Name, description AS Description,
                   unit_name AS Unit, price AS PriceCents, quantity AS Quantity, discount_type AS DiscountType,
                   discount AS DiscountValue, tax AS TaxCents, total AS TotalCents, item_id AS ItemLegacyId
            FROM invoice_items ORDER BY invoice_id, id
            """, cancellationToken: cancellationToken))).ToList();

        var payments = (await legacy.QueryAsync<LegacyPaymentRow>(new CommandDefinition(
            """
            SELECT p.id AS LegacyId, p.payment_number AS PaymentNumber, p.payment_date AS PaymentDate,
                   p.notes AS Notes, p.amount AS AmountCents, p.invoice_id AS InvoiceLegacyId,
                   pm.name AS Method, p.created_at AS CreatedAt
            FROM payments p LEFT JOIN payment_methods pm ON pm.id = p.payment_method_id
            ORDER BY p.id
            """, cancellationToken: cancellationToken))).ToList();

        var admin = await legacy.QuerySingleOrDefaultAsync<LegacyAdminRow>(new CommandDefinition(
            """
            SELECT email AS Email, password AS PasswordHash, name AS Name
            FROM users WHERE role = 'super admin' ORDER BY id LIMIT 1
            """, cancellationToken: cancellationToken));

        await using var target = await db.OpenAsync(cancellationToken);
        await using var transaction = await target.BeginTransactionAsync(cancellationToken);

        if (replaceExisting)
        {
            log?.Invoke("Clearing existing invoices, payments, customers and catalogue");
            await target.ExecuteAsync(new CommandDefinition("DELETE FROM payments", transaction: transaction, cancellationToken: cancellationToken));
            await target.ExecuteAsync(new CommandDefinition("DELETE FROM invoice_lines", transaction: transaction, cancellationToken: cancellationToken));
            await target.ExecuteAsync(new CommandDefinition("DELETE FROM invoices", transaction: transaction, cancellationToken: cancellationToken));
            await target.ExecuteAsync(new CommandDefinition("DELETE FROM customers", transaction: transaction, cancellationToken: cancellationToken));
            await target.ExecuteAsync(new CommandDefinition("DELETE FROM items", transaction: transaction, cancellationToken: cancellationToken));
        }

        var targetCompanyId = await target.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT id FROM companies ORDER BY id LIMIT 1", transaction: transaction, cancellationToken: cancellationToken));

        await target.ExecuteAsync(new CommandDefinition(
            """
            UPDATE companies SET name = @Name, email = @Email, phone = @Phone,
                address_line1 = @AddressLine1, address_line2 = @AddressLine2, city = @City, state = @State,
                zip = @Zip, country = @Country, currency_code = @CurrencyCode, currency_symbol = @CurrencySymbol,
                currency_decimals = @CurrencyDecimals, invoice_prefix = @InvoicePrefix,
                default_notes = COALESCE(@DefaultNotes, default_notes), updated_at = NOW()
            WHERE id = @Id
            """,
            new
            {
                Id = targetCompanyId,
                Name = companyName,
                Email = (string?)null,
                Phone = (string?)null,
                AddressLine1 = companyAddress?.Line1,
                AddressLine2 = companyAddress?.Line2,
                City = companyAddress?.City,
                State = companyAddress?.State,
                Zip = companyAddress?.Zip,
                Country = companyAddress?.Country,
                CurrencyCode = currencyCode,
                CurrencySymbol = currencySymbol,
                CurrencyDecimals = currencyDecimals,
                InvoicePrefix = invoicePrefix,
                DefaultNotes = defaultNotes
            }, transaction, cancellationToken: cancellationToken));
        result.CompanyName = companyName;

        var customerMap = await LoadMapAsync(target, transaction, "customers", cancellationToken);
        foreach (var user in users)
        {
            if (customerMap.ContainsKey(user.LegacyId))
            {
                result.Skipped++;
                continue;
            }

            var userAddresses = addresses.Where(a => a.UserId == user.LegacyId).ToList();
            var billing = userAddresses.FirstOrDefault(a => string.Equals(a.Type, "billing", StringComparison.OrdinalIgnoreCase))
                          ?? userAddresses.FirstOrDefault();
            var shipping = userAddresses.FirstOrDefault(a => string.Equals(a.Type, "shipping", StringComparison.OrdinalIgnoreCase))
                           ?? billing;

            var customerCurrency = ResolveCurrency(user.CurrencyId);
            usedCurrencies.Add(customerCurrency.Code);
            customerCurrencies[user.LegacyId] = customerCurrency;

            await target.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO customers (name, contact_name, email, phone,
                    billing_line1, billing_line2, billing_city, billing_state, billing_zip, billing_country,
                    shipping_line1, shipping_line2, shipping_city, shipping_state, shipping_zip, shipping_country,
                    currency_code, currency_symbol, currency_decimals,
                    legacy_id, created_at, updated_at)
                VALUES (@Name, @ContactName, @Email, @Phone,
                    @BillingLine1, @BillingLine2, @BillingCity, @BillingState, @BillingZip, @BillingCountry,
                    @ShippingLine1, @ShippingLine2, @ShippingCity, @ShippingState, @ShippingZip, @ShippingCountry,
                    @CurrencyCode, @CurrencySymbol, @CurrencyDecimals,
                    @LegacyId, @CreatedAt, @CreatedAt)
                """,
                new
                {
                    user.Name,
                    user.ContactName,
                    user.Email,
                    user.Phone,
                    BillingLine1 = billing?.Line1,
                    BillingLine2 = billing?.Line2,
                    BillingCity = billing?.City,
                    BillingState = billing?.State,
                    BillingZip = billing?.Zip,
                    BillingCountry = billing?.Country,
                    ShippingLine1 = shipping?.Line1,
                    ShippingLine2 = shipping?.Line2,
                    ShippingCity = shipping?.City,
                    ShippingState = shipping?.State,
                    ShippingZip = shipping?.Zip,
                    ShippingCountry = shipping?.Country,
                    CurrencyCode = customerCurrency.Code,
                    CurrencySymbol = customerCurrency.Symbol,
                    CurrencyDecimals = customerCurrency.Decimals,
                    user.LegacyId,
                    CreatedAt = NormalizeTimestamp(user.CreatedAt)
                }, transaction, cancellationToken: cancellationToken));

            customerMap[user.LegacyId] = await LastInsertIdAsync(target, transaction, cancellationToken);
            result.Customers++;
        }

        var itemMap = await LoadMapAsync(target, transaction, "items", cancellationToken);
        foreach (var item in items)
        {
            if (itemMap.ContainsKey(item.LegacyId))
            {
                result.Skipped++;
                continue;
            }

            await target.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO items (name, description, unit, unit_price, legacy_id, created_at)
                VALUES (@Name, @Description, @Unit, @UnitPrice, @LegacyId, @CreatedAt)
                """,
                new
                {
                    item.Name,
                    item.Description,
                    item.Unit,
                    UnitPrice = ToMoney(item.PriceCents),
                    item.LegacyId,
                    CreatedAt = NormalizeTimestamp(item.CreatedAt)
                }, transaction, cancellationToken: cancellationToken));

            itemMap[item.LegacyId] = await LastInsertIdAsync(target, transaction, cancellationToken);
            result.Items++;
        }

        var invoiceMap = await LoadMapAsync(target, transaction, "invoices", cancellationToken);
        foreach (var invoice in invoices)
        {
            if (invoiceMap.ContainsKey(invoice.LegacyId))
            {
                result.Skipped++;
                continue;
            }

            if (invoice.CustomerLegacyId is null || !customerMap.TryGetValue(invoice.CustomerLegacyId.Value, out var customerId))
            {
                result.Warnings.Add($"Invoice {invoice.InvoiceNumber} skipped: its customer no longer exists.");
                result.Skipped++;
                continue;
            }

            var legacyCustomerId = invoice.CustomerLegacyId!.Value;
            var noteCurrencyCode = CurrencyCodeFromNotes(invoice.Notes);
            var invoiceCurrency = noteCurrencyCode is not null && currenciesByCode.ContainsKey(noteCurrencyCode)
                ? ResolveCurrency(null, noteCurrencyCode)
                : customerCurrencies.TryGetValue(legacyCustomerId, out var customerDefault)
                    ? customerDefault
                    : (Code: currencyCode, Symbol: currencySymbol, Decimals: currencyDecimals);
            usedCurrencies.Add(invoiceCurrency.Code);

            var total = ToMoney(invoice.TotalCents);
            var due = ToMoney(invoice.DueCents);
            var paid = total - due;
            if (paid < 0) paid = 0;
            if (total <= 0) total = due + paid;

            await target.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO invoices (invoice_number, invoice_date, due_date, reference_number, status, customer_id,
                    currency_code, currency_symbol, currency_decimals,
                    sub_total, discount_amount, discount_type, discount_value, tax_amount, total, paid_amount, due_amount, notes,
                    legacy_id, created_at, updated_at)
                VALUES (@InvoiceNumber, @InvoiceDate, @DueDate, @ReferenceNumber, @Status, @CustomerId,
                    @CurrencyCode, @CurrencySymbol, @CurrencyDecimals,
                    @SubTotal, @DiscountAmount, @DiscountType, @DiscountValue, @TaxAmount, @Total, @PaidAmount, @DueAmount, @Notes,
                    @LegacyId, @CreatedAt, @UpdatedAt)
                """,
                new
                {
                    InvoiceNumber = string.IsNullOrWhiteSpace(invoice.InvoiceNumber) ? $"INV-{invoice.LegacyId:0000}" : invoice.InvoiceNumber.Trim(),
                    InvoiceDate = NormalizeDate(invoice.InvoiceDate),
                    DueDate = NormalizeDate(invoice.DueDate),
                    ReferenceNumber = invoice.ReferenceNumber,
                    Status = MapStatus(invoice.Status),
                    CustomerId = customerId,
                    CurrencyCode = invoiceCurrency.Code,
                    CurrencySymbol = invoiceCurrency.Symbol,
                    CurrencyDecimals = invoiceCurrency.Decimals,
                    SubTotal = ToMoney(invoice.SubTotalCents),
                    DiscountAmount = ToMoney(invoice.DiscountCents),
                    DiscountType = string.Equals(invoice.DiscountType, "percent", StringComparison.OrdinalIgnoreCase) ? "percent" : "fixed",
                    DiscountValue = invoice.DiscountTypeValue,
                    TaxAmount = ToMoney(invoice.TaxCents),
                    Total = total,
                    PaidAmount = paid,
                    DueAmount = due,
                    Notes = invoice.Notes,
                    invoice.LegacyId,
                    CreatedAt = NormalizeTimestamp(invoice.CreatedAt),
                    UpdatedAt = NormalizeTimestamp(invoice.UpdatedAt)
                }, transaction, cancellationToken: cancellationToken));

            var newInvoiceId = await LastInsertIdAsync(target, transaction, cancellationToken);
            invoiceMap[invoice.LegacyId] = newInvoiceId;
            result.Invoices++;

            var invoiceLines = lines.Where(line => line.InvoiceLegacyId == invoice.LegacyId).ToList();
            var order = 0;
            var hasLineTax = invoiceLines.Any(line => line.TaxCents != 0);
            foreach (var line in invoiceLines)
            {
                int? itemId = line.ItemLegacyId is not null && itemMap.TryGetValue(line.ItemLegacyId.Value, out var mappedItem)
                    ? mappedItem
                    : null;

                await target.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO invoice_lines (invoice_id, name, description, unit, quantity, unit_price,
                        discount_percent, tax_percent, line_total, sort_order, item_id, legacy_id)
                    VALUES (@InvoiceId, @Name, @Description, @Unit, @Quantity, @UnitPrice,
                        @DiscountPercent, @TaxPercent, @LineTotal, @SortOrder, @ItemId, @LegacyId)
                    """,
                    new
                    {
                        InvoiceId = newInvoiceId,
                        Name = string.IsNullOrWhiteSpace(line.Name) ? "Item" : line.Name.Trim(),
                        line.Description,
                        line.Unit,
                        Quantity = line.Quantity <= 0 ? 1 : line.Quantity,
                        UnitPrice = ToMoney(line.PriceCents),
                        DiscountPercent = string.Equals(line.DiscountType, "percent", StringComparison.OrdinalIgnoreCase)
                            ? line.DiscountValue
                            : 0m,
                        TaxPercent = 0m,
                        LineTotal = ToMoney(line.TotalCents),
                        SortOrder = order++,
                        ItemId = itemId,
                        line.LegacyId
                    }, transaction, cancellationToken: cancellationToken));
                result.InvoiceLines++;
            }

            if (hasLineTax)
            {
                result.Warnings.Add($"Invoice {invoice.InvoiceNumber} had line taxes as amounts only; percentages were set to 0.");
            }
        }

        foreach (var code in usedCurrencies)
        {
            var resolved = ResolveCurrency(null, code);
            await target.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO currencies (code, name, symbol, decimals) VALUES (@Code, @Code, @Symbol, @Decimals)
                ON DUPLICATE KEY UPDATE symbol = VALUES(symbol), decimals = VALUES(decimals)
                """,
                new { resolved.Code, resolved.Symbol, resolved.Decimals },
                transaction, cancellationToken: cancellationToken));
        }

        // Payments are matched to invoices that were imported.
        var paymentMap = await LoadMapAsync(target, transaction, "payments", cancellationToken);
        foreach (var payment in payments)
        {
            if (paymentMap.ContainsKey(payment.LegacyId))
            {
                result.Skipped++;
                continue;
            }

            if (payment.InvoiceLegacyId is null || !invoiceMap.TryGetValue(payment.InvoiceLegacyId.Value, out var invoiceId))
            {
                result.Warnings.Add($"Payment {payment.PaymentNumber} skipped: its invoice is missing.");
                result.Skipped++;
                continue;
            }

            var customerId = await target.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT customer_id FROM invoices WHERE id = @Id", new { Id = invoiceId },
                transaction, cancellationToken: cancellationToken));

            await target.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO payments (payment_number, payment_date, invoice_id, customer_id, amount, method, notes, legacy_id, created_at)
                VALUES (@PaymentNumber, @PaymentDate, @InvoiceId, @CustomerId, @Amount, @Method, @Notes, @LegacyId, @CreatedAt)
                """,
                new
                {
                    PaymentNumber = string.IsNullOrWhiteSpace(payment.PaymentNumber) ? $"PAY-{payment.LegacyId:000000}" : payment.PaymentNumber.Trim(),
                    PaymentDate = NormalizeDate(payment.PaymentDate),
                    InvoiceId = invoiceId,
                    CustomerId = customerId,
                    Amount = ToMoney(payment.AmountCents),
                    Method = payment.Method,
                    payment.Notes,
                    payment.LegacyId,
                    CreatedAt = NormalizeTimestamp(payment.CreatedAt)
                }, transaction, cancellationToken: cancellationToken));
            result.Payments++;
        }

        var maxSequence = invoices
            .Select(row => SequenceFromNumber(row.InvoiceNumber))
            .DefaultIfEmpty(0)
            .Max();

        // Never move the counter backwards: invoices created in this app may be numbered higher.
        await target.ExecuteAsync(new CommandDefinition(
            "UPDATE companies SET invoice_prefix = @Prefix, invoice_next_sequence = GREATEST(invoice_next_sequence, @Next) WHERE id = @Id",
            new { Prefix = invoicePrefix, Next = Math.Max(maxSequence + 1, 1), Id = targetCompanyId },
            transaction, cancellationToken: cancellationToken));

        if (admin is not null && !string.IsNullOrWhiteSpace(admin.Email) && !string.IsNullOrWhiteSpace(admin.PasswordHash))
        {
            var exists = await target.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT COUNT(*) FROM app_users WHERE email = @Email", new { admin.Email },
                transaction, cancellationToken: cancellationToken));
            if (exists == 0)
            {
                await target.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO app_users (email, password_hash, display_name, created_at) VALUES (@Email, @Hash, @Name, NOW())",
                    new { admin.Email, Hash = admin.PasswordHash, Name = admin.Name ?? "Administrator" },
                    transaction, cancellationToken: cancellationToken));
                result.CreatedLoginFor = admin.Email;
            }
        }

        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Crater import finished: {Summary}", result.ToString());
        log?.Invoke($"Imported: {result.Customers} customers, {result.Items} items, {result.Invoices} invoices, " +
                    $"{result.InvoiceLines} invoice lines, {result.Payments} payments.");
        return result;
    }

    private static async Task<Dictionary<int, int>> LoadMapAsync(MySqlConnection connection, MySqlTransaction transaction, string table, CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<LegacyMapRow>(new CommandDefinition(
            $"SELECT legacy_id AS LegacyId, id AS Id FROM {table} WHERE legacy_id IS NOT NULL",
            transaction: transaction, cancellationToken: cancellationToken));
        return rows.ToDictionary(row => row.LegacyId, row => row.Id);
    }

    private static Task<int> LastInsertIdAsync(MySqlConnection connection, MySqlTransaction transaction, CancellationToken cancellationToken) =>
        connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT LAST_INSERT_ID()", transaction: transaction, cancellationToken: cancellationToken));

    private static decimal ToMoney(long cents) => cents / 100m;

    private static string? CurrencyCodeFromNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return null;

        var match = Regex.Match(notes, "stated in\\s+([A-Za-z]{3})");
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    private static string MapStatus(string? status) => status?.Trim().ToUpperInvariant() switch
    {
        "COMPLETED" => "Completed",
        "SENT" or "VIEWED" => "Sent",
        _ => "Draft"
    };

    private static DateTime NormalizeDate(DateTime value) =>
        value.Year is < 1900 or > 2200 ? DateTime.Today : value.Date;

    private static DateTime NormalizeTimestamp(DateTime? value) =>
        value is null || value.Value.Year is < 1900 or > 2200 ? DateTime.Now : value.Value;

    private static int SequenceFromNumber(string? invoiceNumber)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber)) return 0;

        var match = Regex.Match(invoiceNumber, @"(\d{4})(\d+)\s*$");
        if (match.Success && int.TryParse(match.Groups[2].Value, out var sequence)) return sequence;

        var digits = Regex.Match(invoiceNumber, @"(\d+)\s*$");
        return digits.Success && int.TryParse(digits.Groups[1].Value, out var value) ? value : 0;
    }

    private static string ResolveSymbol(string code, string? legacySymbol)
    {
        if (KnownSymbols.TryGetValue(code, out var known)) return known;
        if (!string.IsNullOrWhiteSpace(legacySymbol) && legacySymbol.All(c => c < 128)) return legacySymbol.Trim();
        return code + " ";
    }

    private static string? ExtractHeading(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;

        var match = Regex.Match(html, "<h[1-3][^>]*>(.*?)</h[1-3]>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!match.Success) return null;

        var text = WebUtility.HtmlDecode(Regex.Replace(match.Groups[1].Value, "<[^>]+>", " "));
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length == 0 ? null : text;
    }

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length] + "...";

    private sealed class LegacySettingRow
    {
        public string? Name { get; set; }
        public string? Value { get; set; }
    }

    private sealed class LegacyCompanyRow
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private sealed class LegacyCurrencyRow
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public string? Symbol { get; set; }
        public int Decimals { get; set; }
    }

    private sealed class LegacyUserRow
    {
        public int LegacyId { get; set; }
        public string Name { get; set; } = "";
        public string? ContactName { get; set; }
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public int? CurrencyId { get; set; }
        public DateTime? CreatedAt { get; set; }
    }

    private sealed class LegacyAddressRow
    {
        public int UserId { get; set; }
        public string? Type { get; set; }
        public string? Line1 { get; set; }
        public string? Line2 { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public string? Zip { get; set; }
        public string? Country { get; set; }
    }

    private sealed class LegacyItemRow
    {
        public int LegacyId { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string? Unit { get; set; }
        public long PriceCents { get; set; }
        public DateTime? CreatedAt { get; set; }
    }

    private sealed class LegacyInvoiceRow
    {
        public int LegacyId { get; set; }
        public DateTime InvoiceDate { get; set; }
        public DateTime DueDate { get; set; }
        public string? InvoiceNumber { get; set; }
        public string? ReferenceNumber { get; set; }
        public string? Status { get; set; }
        public string? Notes { get; set; }
        public string? DiscountType { get; set; }
        public decimal DiscountTypeValue { get; set; }
        public long SubTotalCents { get; set; }
        public long DiscountCents { get; set; }
        public long TaxCents { get; set; }
        public long TotalCents { get; set; }
        public long DueCents { get; set; }
        public int? CustomerLegacyId { get; set; }
        public DateTime? CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    private sealed class LegacyLineRow
    {
        public int LegacyId { get; set; }
        public int InvoiceLegacyId { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? Unit { get; set; }
        public long PriceCents { get; set; }
        public decimal Quantity { get; set; }
        public string? DiscountType { get; set; }
        public decimal DiscountValue { get; set; }
        public long TaxCents { get; set; }
        public long TotalCents { get; set; }
        public int? ItemLegacyId { get; set; }
    }

    private sealed class LegacyPaymentRow
    {
        public int LegacyId { get; set; }
        public string? PaymentNumber { get; set; }
        public DateTime PaymentDate { get; set; }
        public string? Notes { get; set; }
        public long AmountCents { get; set; }
        public int? InvoiceLegacyId { get; set; }
        public string? Method { get; set; }
        public DateTime? CreatedAt { get; set; }
    }

    private sealed class LegacyAdminRow
    {
        public string? Email { get; set; }
        public string? PasswordHash { get; set; }
        public string? Name { get; set; }
    }

    private sealed class LegacyMapRow
    {
        public int LegacyId { get; set; }
        public int Id { get; set; }
    }
}
