using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CraterNet.Web.Data;
using Dapper;
using MySqlConnector;

namespace CraterNet.Web.Services;

/// <summary>
/// Full-database export/restore in plain SQL. Includes every table, so logins
/// (bcrypt hashes), invoices, customers, payments and settings all travel together.
/// </summary>
public sealed class DatabaseBackupService(Db db, IWebHostEnvironment environment, ILogger<DatabaseBackupService> logger)
{
    public string BackupFolder => Path.Combine(environment.ContentRootPath, "App_Data", "backups");

    public async Task<(string FileName, byte[] Content)> ExportAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);

        var builder = new StringBuilder();
        builder.AppendLine("-- CraterNet database backup");
        builder.AppendLine($"-- Created : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"-- Database: {db.Builder().Database}");
        builder.AppendLine("-- Contains password hashes — keep this file private.");
        builder.AppendLine();
        builder.AppendLine("SET NAMES utf8mb4;");
        builder.AppendLine("SET FOREIGN_KEY_CHECKS=0;");
        builder.AppendLine("SET SQL_MODE='NO_AUTO_VALUE_ON_ZERO';");
        builder.AppendLine();

        var tables = (await connection.QueryAsync<string>(new CommandDefinition("SHOW TABLES", cancellationToken: cancellationToken))).ToList();
        var ordered = await OrderByDependenciesAsync(connection, tables, cancellationToken);

        foreach (var table in ordered)
        {
            var create = await GetCreateStatementAsync(connection, table, cancellationToken);
            builder.AppendLine($"-- Table `{table}`");
            builder.AppendLine($"DROP TABLE IF EXISTS `{table}`;");
            builder.AppendLine($"{create};");
            builder.AppendLine();

            await AppendInsertsAsync(connection, table, builder, cancellationToken);
            builder.AppendLine();
        }

        builder.AppendLine("SET FOREIGN_KEY_CHECKS=1;");

        var fileName = $"craternet-{DateTime.Now:yyyy-MM-dd-HHmmss}.sql";
        return (fileName, Encoding.UTF8.GetBytes(builder.ToString()));
    }

    /// <summary>Restores a backup over the current database. Returns the tables restored and the safety snapshot path.</summary>
    public async Task<(int Tables, string SnapshotPath)> RestoreAsync(string sqlFilePath, CancellationToken cancellationToken = default)
    {
        var sql = await File.ReadAllTextAsync(sqlFilePath, cancellationToken);

        if (!Regex.IsMatch(sql, "CREATE TABLE\\s+`?app_users`?", RegexOptions.IgnoreCase))
        {
            throw new InvalidOperationException(
                "This file does not look like a CraterNet backup — it has no app_users table. Nothing was changed.");
        }

        var snapshotPath = await SaveSnapshotAsync(cancellationToken);
        logger.LogInformation("Restoring {File}; current database saved to {Snapshot}", sqlFilePath, snapshotPath);

        await using var connection = await db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition("SET FOREIGN_KEY_CHECKS=0", cancellationToken: cancellationToken));

        var existing = (await connection.QueryAsync<string>(new CommandDefinition("SHOW TABLES", cancellationToken: cancellationToken))).ToList();
        foreach (var table in existing)
        {
            await connection.ExecuteAsync(new CommandDefinition($"DROP TABLE IF EXISTS `{table}`", cancellationToken: cancellationToken));
        }

        var tables = 0;
        foreach (var statement in SqlScript.SplitStatements(sql))
        {
            if (!SqlScript.ShouldExecute(statement)) continue;

            if (statement.TrimStart().StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase)) tables++;

            await connection.ExecuteAsync(new CommandDefinition(statement, commandTimeout: 300, cancellationToken: cancellationToken));
        }

        await connection.ExecuteAsync(new CommandDefinition("SET FOREIGN_KEY_CHECKS=1", cancellationToken: cancellationToken));
        return (tables, snapshotPath);
    }

    /// <summary>Writes a copy of the current database to App_Data/backups before a restore.</summary>
    public async Task<string> SaveSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var (name, content) = await ExportAsync(cancellationToken);
        Directory.CreateDirectory(BackupFolder);

        var path = Path.Combine(BackupFolder, $"pre-restore-{DateTime.Now:yyyyMMdd-HHmmss}.sql");
        await File.WriteAllBytesAsync(path, content, cancellationToken);
        _ = name;
        return path;
    }

    public async Task<IReadOnlyList<TableSummary>> TablesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var tables = (await connection.QueryAsync<string>(new CommandDefinition("SHOW TABLES", cancellationToken: cancellationToken)))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var summaries = new List<TableSummary>(tables.Count);
        foreach (var table in tables)
        {
            var rows = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                $"SELECT COUNT(*) FROM `{table}`", cancellationToken: cancellationToken));
            summaries.Add(new TableSummary(table, rows));
        }

        return summaries;
    }

    private static async Task<string> GetCreateStatementAsync(MySqlConnection connection, string table, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SHOW CREATE TABLE `{table}`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return reader.GetString(1);
    }

    private static async Task AppendInsertsAsync(MySqlConnection connection, string table, StringBuilder builder, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM `{table}`";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var columns = new string[reader.FieldCount];
        for (var index = 0; index < reader.FieldCount; index++) columns[index] = reader.GetName(index);

        var columnList = "(" + string.Join(", ", columns.Select(column => $"`{column}`")) + ")";
        var rows = new StringBuilder();
        var rowCount = 0;

        while (await reader.ReadAsync(cancellationToken))
        {
            var values = new string[reader.FieldCount];
            for (var index = 0; index < reader.FieldCount; index++)
            {
                values[index] = FormatValue(reader.GetValue(index));
            }

            if (rowCount > 0) rows.AppendLine(",");
            rows.Append('(').Append(string.Join(", ", values)).Append(')');
            rowCount++;

            if (rowCount >= 200)
            {
                builder.AppendLine($"INSERT INTO `{table}` {columnList} VALUES");
                builder.AppendLine(rows.ToString()).AppendLine(";");
                rows.Clear();
                rowCount = 0;
            }
        }

        if (rowCount > 0)
        {
            builder.AppendLine($"INSERT INTO `{table}` {columnList} VALUES");
            builder.AppendLine(rows.ToString()).AppendLine(";");
        }
    }

    private static string FormatValue(object value) => value switch
    {
        DBNull => "NULL",
        null => "NULL",
        string text => Quote(text),
        DateTime dateTime => $"'{dateTime:yyyy-MM-dd HH:mm:ss}'",
        bool flag => flag ? "1" : "0",
        byte[] bytes => $"X'{Convert.ToHexString(bytes)}'",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Quote(value.ToString() ?? string.Empty)
    };

    private static string Quote(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('\'');
        foreach (var character in value)
        {
            switch (character)
            {
                case '\0': builder.Append("\\0"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\\': builder.Append("\\\\"); break;
                case '\'': builder.Append("\\'"); break;
                case '"': builder.Append("\\\""); break;
                case '\u001a': builder.Append("\\Z"); break;
                default: builder.Append(character); break;
            }
        }

        builder.Append('\'');
        return builder.ToString();
    }

    /// <summary>Parents before children, so CREATE TABLE order is safe even with FK checks on.</summary>
    private static async Task<List<string>> OrderByDependenciesAsync(MySqlConnection connection, IReadOnlyList<string> tables, CancellationToken cancellationToken)
    {
        var edges = await connection.QueryAsync<FkEdge>(new CommandDefinition(
            """
            SELECT TABLE_NAME AS Child, REFERENCED_TABLE_NAME AS Parent
            FROM information_schema.KEY_COLUMN_USAGE
            WHERE TABLE_SCHEMA = DATABASE() AND REFERENCED_TABLE_NAME IS NOT NULL
            """,
            cancellationToken: cancellationToken));

        var parents = tables.ToDictionary(table => table, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        foreach (var edge in edges)
        {
            if (parents.ContainsKey(edge.Child) && parents.ContainsKey(edge.Parent) && !string.Equals(edge.Child, edge.Parent, StringComparison.OrdinalIgnoreCase))
            {
                parents[edge.Child].Add(edge.Parent);
            }
        }

        var ordered = new List<string>(tables.Count);
        var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = tables.OrderBy(table => table, StringComparer.OrdinalIgnoreCase).ToList();

        while (pending.Count > 0)
        {
            var ready = pending.Where(table => parents[table].All(emitted.Contains)).ToList();
            if (ready.Count == 0)
            {
                // Cycle (shouldn't happen) — emit the rest alphabetically.
                ordered.AddRange(pending);
                break;
            }

            foreach (var table in ready)
            {
                ordered.Add(table);
                emitted.Add(table);
                pending.Remove(table);
            }
        }

        return ordered;
    }

    private sealed class FkEdge
    {
        public string Child { get; set; } = "";
        public string Parent { get; set; } = "";
    }
}

public sealed record TableSummary(string Name, long Rows);
