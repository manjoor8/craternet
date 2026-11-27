using CraterNet.Web.Models;
using Dapper;
using MySqlConnector;

namespace CraterNet.Web.Data;

/// <summary>Creates the database and tables on first run, and seeds the minimum rows.</summary>
public sealed class SchemaInitializer(Db db, IConfiguration configuration, ILogger<SchemaInitializer> logger)
{
    private static readonly string[] Statements =
    [
        """
        CREATE TABLE IF NOT EXISTS companies (
            id INT NOT NULL AUTO_INCREMENT,
            name VARCHAR(255) NOT NULL,
            email VARCHAR(255) NULL,
            phone VARCHAR(64) NULL,
            address_line1 VARCHAR(255) NULL,
            address_line2 VARCHAR(255) NULL,
            city VARCHAR(128) NULL,
            state VARCHAR(128) NULL,
            zip VARCHAR(32) NULL,
            country VARCHAR(128) NULL,
            tax_id VARCHAR(64) NULL,
            currency_code VARCHAR(8) NOT NULL DEFAULT 'INR',
            currency_symbol VARCHAR(8) NOT NULL DEFAULT '₹',
            currency_decimals TINYINT NOT NULL DEFAULT 2,
            invoice_prefix VARCHAR(16) NOT NULL DEFAULT 'INV',
            invoice_next_sequence INT NOT NULL DEFAULT 1,
            default_notes TEXT NULL,
            tax_label VARCHAR(64) NOT NULL DEFAULT 'Tax',
            updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            PRIMARY KEY (id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS customers (
            id INT NOT NULL AUTO_INCREMENT,
            name VARCHAR(255) NOT NULL,
            contact_name VARCHAR(255) NULL,
            email VARCHAR(255) NULL,
            phone VARCHAR(64) NULL,
            billing_line1 VARCHAR(255) NULL,
            billing_line2 VARCHAR(255) NULL,
            billing_city VARCHAR(128) NULL,
            billing_state VARCHAR(128) NULL,
            billing_zip VARCHAR(32) NULL,
            billing_country VARCHAR(128) NULL,
            shipping_line1 VARCHAR(255) NULL,
            shipping_line2 VARCHAR(255) NULL,
            shipping_city VARCHAR(128) NULL,
            shipping_state VARCHAR(128) NULL,
            shipping_zip VARCHAR(32) NULL,
            shipping_country VARCHAR(128) NULL,
            notes TEXT NULL,
            currency_code VARCHAR(8) NOT NULL DEFAULT 'INR',
            currency_symbol VARCHAR(8) NOT NULL DEFAULT '₹',
            currency_decimals TINYINT NOT NULL DEFAULT 2,
            legacy_id INT NULL,
            created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            PRIMARY KEY (id),
            KEY ix_customers_legacy (legacy_id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS items (
            id INT NOT NULL AUTO_INCREMENT,
            name VARCHAR(255) NOT NULL,
            description TEXT NULL,
            unit VARCHAR(64) NULL,
            unit_price DECIMAL(18,2) NOT NULL DEFAULT 0,
            legacy_id INT NULL,
            created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            PRIMARY KEY (id),
            KEY ix_items_legacy (legacy_id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS invoices (
            id INT NOT NULL AUTO_INCREMENT,
            invoice_number VARCHAR(64) NOT NULL,
            invoice_date DATE NOT NULL,
            due_date DATE NOT NULL,
            reference_number VARCHAR(64) NULL,
            status VARCHAR(16) NOT NULL DEFAULT 'Draft',
            customer_id INT NOT NULL,
            sub_total DECIMAL(18,2) NOT NULL DEFAULT 0,
            discount_amount DECIMAL(18,2) NOT NULL DEFAULT 0,
            discount_type VARCHAR(16) NOT NULL DEFAULT 'fixed',
            discount_value DECIMAL(18,2) NOT NULL DEFAULT 0,
            tax_amount DECIMAL(18,2) NOT NULL DEFAULT 0,
            total DECIMAL(18,2) NOT NULL DEFAULT 0,
            paid_amount DECIMAL(18,2) NOT NULL DEFAULT 0,
            due_amount DECIMAL(18,2) NOT NULL DEFAULT 0,
            notes TEXT NULL,
            currency_code VARCHAR(8) NOT NULL DEFAULT 'INR',
            currency_symbol VARCHAR(8) NOT NULL DEFAULT '₹',
            currency_decimals TINYINT NOT NULL DEFAULT 2,
            created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            legacy_id INT NULL,
            PRIMARY KEY (id),
            UNIQUE KEY ux_invoices_number (invoice_number),
            KEY ix_invoices_customer (customer_id),
            KEY ix_invoices_legacy (legacy_id),
            CONSTRAINT fk_invoices_customer FOREIGN KEY (customer_id) REFERENCES customers (id)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS invoice_lines (
            id INT NOT NULL AUTO_INCREMENT,
            invoice_id INT NOT NULL,
            name VARCHAR(255) NOT NULL,
            description TEXT NULL,
            unit VARCHAR(64) NULL,
            quantity DECIMAL(18,2) NOT NULL DEFAULT 1,
            unit_price DECIMAL(18,2) NOT NULL DEFAULT 0,
            discount_percent DECIMAL(9,2) NOT NULL DEFAULT 0,
            tax_percent DECIMAL(9,2) NOT NULL DEFAULT 0,
            line_total DECIMAL(18,2) NOT NULL DEFAULT 0,
            sort_order INT NOT NULL DEFAULT 0,
            item_id INT NULL,
            legacy_id INT NULL,
            PRIMARY KEY (id),
            KEY ix_lines_invoice (invoice_id),
            KEY ix_lines_legacy (legacy_id),
            CONSTRAINT fk_lines_invoice FOREIGN KEY (invoice_id) REFERENCES invoices (id) ON DELETE CASCADE
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS payments (
            id INT NOT NULL AUTO_INCREMENT,
            payment_number VARCHAR(64) NOT NULL,
            payment_date DATE NOT NULL,
            invoice_id INT NULL,
            customer_id INT NULL,
            amount DECIMAL(18,2) NOT NULL DEFAULT 0,
            method VARCHAR(64) NULL,
            notes TEXT NULL,
            legacy_id INT NULL,
            created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            PRIMARY KEY (id),
            KEY ix_payments_invoice (invoice_id),
            KEY ix_payments_legacy (legacy_id),
            CONSTRAINT fk_payments_invoice FOREIGN KEY (invoice_id) REFERENCES invoices (id) ON DELETE CASCADE
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS payment_methods (
            id INT NOT NULL AUTO_INCREMENT,
            name VARCHAR(64) NOT NULL,
            PRIMARY KEY (id),
            UNIQUE KEY ux_payment_methods_name (name)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS currencies (
            code VARCHAR(8) NOT NULL,
            name VARCHAR(64) NOT NULL,
            symbol VARCHAR(8) NOT NULL,
            decimals TINYINT NOT NULL DEFAULT 2,
            PRIMARY KEY (code)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """,
        """
        CREATE TABLE IF NOT EXISTS app_users (
            id INT NOT NULL AUTO_INCREMENT,
            email VARCHAR(255) NOT NULL,
            password_hash VARCHAR(255) NOT NULL,
            display_name VARCHAR(255) NULL,
            created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            PRIMARY KEY (id),
            UNIQUE KEY ux_app_users_email (email)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci
        """
    ];

    private static readonly string[] DefaultPaymentMethods =
    [
        "Bank Transfer", "Cash", "Cheque", "Credit Card", "UPI", "Other"
    ];

    /// <summary>Columns added after the first release; applied to existing databases too.</summary>
    private static readonly (string Table, string Column, string Definition)[] ColumnMigrations =
    [
        ("customers", "currency_code", "VARCHAR(8) NOT NULL DEFAULT 'INR'"),
        ("customers", "currency_symbol", "VARCHAR(8) NOT NULL DEFAULT '₹'"),
        ("customers", "currency_decimals", "TINYINT NOT NULL DEFAULT 2"),
        ("invoices", "currency_code", "VARCHAR(8) NOT NULL DEFAULT 'INR'"),
        ("invoices", "currency_symbol", "VARCHAR(8) NOT NULL DEFAULT '₹'"),
        ("invoices", "currency_decimals", "TINYINT NOT NULL DEFAULT 2")
    ];

    private static readonly (string Code, string Name, string Symbol, int Decimals)[] DefaultCurrencies =
    [
        ("INR", "Indian Rupee", "₹", 2),
        ("USD", "US Dollar", "$", 2),
        ("GBP", "British Pound", "£", 2),
        ("EUR", "Euro", "€", 2),
        ("AED", "UAE Dirham", "AED ", 2),
        ("CAD", "Canadian Dollar", "C$", 2),
        ("AUD", "Australian Dollar", "A$", 2),
        ("SGD", "Singapore Dollar", "S$", 2),
        ("CHF", "Swiss Franc", "CHF ", 2),
        ("JPY", "Japanese Yen", "¥", 0),
        ("ZAR", "South African Rand", "R", 2),
        ("SAR", "Saudi Riyal", "SAR ", 2),
        ("QAR", "Qatari Riyal", "QAR ", 2),
        ("KWD", "Kuwaiti Dinar", "KWD ", 3)
    ];

    public async Task EnsureAsync(CancellationToken cancellationToken = default)
    {
        var builder = db.Builder();
        var database = builder.Database;
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new InvalidOperationException("The 'Default' connection string must include a Database name.");
        }

        var safeDatabase = new string(database.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        builder.Database = string.Empty;
        await using (var server = new MySqlConnection(builder.ConnectionString))
        {
            await server.OpenAsync(cancellationToken);
            await server.ExecuteAsync(
                $"CREATE DATABASE IF NOT EXISTS `{safeDatabase}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        await using var connection = await db.OpenAsync(cancellationToken);
        foreach (var statement in Statements)
        {
            await connection.ExecuteAsync(new CommandDefinition(statement, cancellationToken: cancellationToken));
        }

        await EnsureColumnsAsync(connection, cancellationToken);
        await SeedAsync(connection, cancellationToken);
    }

    private static async Task EnsureColumnsAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        foreach (var (table, column, definition) in ColumnMigrations)
        {
            var exists = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = DATABASE() AND table_name = @Table AND column_name = @Column
                """,
                new { Table = table, Column = column }, cancellationToken: cancellationToken));

            if (exists == 0)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    $"ALTER TABLE `{table}` ADD COLUMN `{column}` {definition}", cancellationToken: cancellationToken));
            }
        }
    }

    private async Task SeedAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        var hasCompany = await connection.ExecuteScalarAsync<long>(
            new CommandDefinition("SELECT COUNT(*) FROM companies", cancellationToken: cancellationToken));
        if (hasCompany == 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO companies (name, currency_code, currency_symbol, currency_decimals, invoice_prefix, invoice_next_sequence, updated_at)
                VALUES (@Name, 'INR', '₹', 2, 'INV', 1, NOW())
                """,
                new { Name = configuration["App:CompanyName"] ?? "My Company" },
                cancellationToken: cancellationToken));
        }

        foreach (var currency in DefaultCurrencies)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO currencies (code, name, symbol, decimals) VALUES (@Code, @Name, @Symbol, @Decimals)
                ON DUPLICATE KEY UPDATE name = VALUES(name)
                """,
                new { currency.Code, currency.Name, currency.Symbol, currency.Decimals },
                cancellationToken: cancellationToken));
        }

        var companyCurrency = await connection.QuerySingleOrDefaultAsync<CurrencyOption>(new CommandDefinition(
            "SELECT currency_code AS Code, currency_symbol AS Symbol, currency_decimals AS Decimals FROM companies ORDER BY id LIMIT 1",
            cancellationToken: cancellationToken));
        if (companyCurrency is { Code.Length: > 0 })
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO currencies (code, name, symbol, decimals) VALUES (@Code, @Code, @Symbol, @Decimals)
                ON DUPLICATE KEY UPDATE symbol = VALUES(symbol)
                """,
                companyCurrency, cancellationToken: cancellationToken));
        }

        foreach (var method in DefaultPaymentMethods)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT IGNORE INTO payment_methods (name) VALUES (@Name)",
                new { Name = method }, cancellationToken: cancellationToken));
        }

        var hasUser = await connection.ExecuteScalarAsync<long>(
            new CommandDefinition("SELECT COUNT(*) FROM app_users", cancellationToken: cancellationToken));
        if (hasUser == 0)
        {
            var email = configuration["App:DefaultAdminEmail"] ?? "admin@crater.local";
            var password = configuration["App:DefaultAdminPassword"] ?? "admin123";
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO app_users (email, password_hash, display_name, created_at) VALUES (@Email, @Hash, @Name, NOW())",
                new { Email = email, Hash = BCrypt.Net.BCrypt.HashPassword(password), Name = "Administrator" },
                cancellationToken: cancellationToken));
            logger.LogWarning("Created the first login account {Email} with the default password from configuration. Change it in Settings.", email);
        }
    }
}
