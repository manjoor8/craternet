using System.Globalization;
using MySqlConnector;

namespace CraterNet.Web.Data;

public sealed class Db
{
    public Db(IConfiguration configuration, ILogger<Db> logger)
    {
        var configured = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

        ConnectionString = Normalize(configured, logger);
    }

    public string ConnectionString { get; }

    public MySqlConnection Create() => new(ConnectionString);

    public async Task<MySqlConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new MySqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public MySqlConnectionStringBuilder Builder() => new(ConnectionString);

    /// <summary>"host:port/database" for diagnostics (the server value never carries a port after normalisation).</summary>
    public string DisplayTarget()
    {
        var builder = Builder();
        var server = builder.Server ?? "";
        var host = server.Contains(':') ? server : $"{server}:{builder.Port}";
        return $"{host}/{builder.Database}";
    }

    /// <summary>
    /// Accepts "Server=host:port" as well as the canonical "Server=host;Port=port".
    /// The driver treats "host:port" as a hostname, which fails DNS with
    /// "Unable to connect to any of the specified MySQL hosts".
    /// </summary>
    private static string Normalize(string connectionString, ILogger logger)
    {
        MySqlConnectionStringBuilder builder;
        try
        {
            builder = new MySqlConnectionStringBuilder(connectionString);
        }
        catch
        {
            // Let the driver report the original problem.
            return connectionString;
        }

        var server = builder.Server;
        if (string.IsNullOrWhiteSpace(server)) return connectionString;

        if (!TrySplitHostPort(server, out var host, out var port)) return connectionString;

        var original = server;
        builder.Server = host;
        builder.Port = port;
        logger.LogWarning(
            "Connection string had a port inside Server ({Original}); using Server={Host};Port={Port} instead.",
            original, host, port);
        return builder.ConnectionString;
    }

    private static bool TrySplitHostPort(string server, out string host, out uint port)
    {
        host = server;
        port = 0;

        // Bracketed IPv6 with optional port: [::1]:3306
        if (server.StartsWith('['))
        {
            var end = server.IndexOf(']');
            if (end < 0) return false;

            var afterBracket = server[(end + 1)..];
            if (!afterBracket.StartsWith(':')) return false;
            if (!uint.TryParse(afterBracket[1..], NumberStyles.None, CultureInfo.InvariantCulture, out port)) return false;
            if (port is 0 or > 65535) return false;

            host = server[1..end];
            return true;
        }

        var colon = server.LastIndexOf(':');
        if (colon <= 0) return false;

        if (!uint.TryParse(server[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port)) return false;
        if (port is 0 or > 65535) return false;

        var candidate = server[..colon];

        // A bare IPv6 address has several colons — leave it alone.
        if (candidate.Contains(':')) return false;

        host = candidate;
        return true;
    }
}
