using CraterNet.Web.Data;
using CraterNet.Web.Services;
using Dapper;

namespace CraterNet.Web.Services;

public static class Cli
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        var command = args[0].Trim().ToLowerInvariant();
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;

        switch (command)
        {
            case "import":
            {
                var file = args.Skip(1).FirstOrDefault(argument => !argument.StartsWith("--")) ?? "invoice.sql";
                var replace = args.Any(argument => argument.Equals("--replace", StringComparison.OrdinalIgnoreCase));
                var fullPath = Path.GetFullPath(file);

                Console.WriteLine($"Importing Crater backup: {fullPath}");
                Console.WriteLine(replace ? "Existing invoices/customers/items will be replaced." : "Existing rows are kept.");

                var importer = provider.GetRequiredService<LegacyImporter>();
                var result = await importer.ImportAsync(fullPath, replace, Console.WriteLine);

                Console.WriteLine();
                Console.WriteLine($"Done. {result}");
                if (result.CompanyName is not null) Console.WriteLine($"Company: {result.CompanyName}");
                if (result.CreatedLoginFor is not null)
                {
                    Console.WriteLine($"Login created for {result.CreatedLoginFor} (your old Crater password still works).");
                }

                foreach (var warning in result.Warnings)
                {
                    Console.WriteLine($"Warning: {warning}");
                }

                return 0;
            }

            case "reset-password":
            {
                if (args.Length < 3)
                {
                    Console.WriteLine("Usage: CraterNet.Web reset-password <email> <new-password>");
                    return 1;
                }

                await provider.GetRequiredService<AuthService>().ResetPasswordAsync(args[1], args[2]);
                Console.WriteLine($"Password updated for {args[1]}.");
                return 0;
            }

            case "info":
            {
                var db = provider.GetRequiredService<Db>();
                var builder = db.Builder();
                Console.WriteLine($"Server   : {builder.Server}:{builder.Port}");
                Console.WriteLine($"Database : {builder.Database}");
                Console.WriteLine($"User     : {builder.UserID}");

                await using var connection = await db.OpenAsync();
                var counts = await connection.QuerySingleAsync<dynamic>(
                    """
                    SELECT
                        (SELECT COUNT(*) FROM invoices) AS Invoices,
                        (SELECT COUNT(*) FROM customers) AS Customers,
                        (SELECT COUNT(*) FROM items) AS Items,
                        (SELECT COUNT(*) FROM payments) AS Payments,
                        (SELECT COUNT(*) FROM app_users) AS Users
                    """);
                Console.WriteLine($"Invoices : {(long)counts.Invoices}");
                Console.WriteLine($"Customers: {(long)counts.Customers}");
                Console.WriteLine($"Items    : {(long)counts.Items}");
                Console.WriteLine($"Payments : {(long)counts.Payments}");
                Console.WriteLine($"Logins   : {(long)counts.Users}");
                return 0;
            }

            default:
                PrintUsage();
                return 1;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("CraterNet command line");
        Console.WriteLine("  import <path-to-invoice.sql> [--replace]   Import a Crater MariaDB backup");
        Console.WriteLine("  reset-password <email> <new-password>      Set a login password");
        Console.WriteLine("  info                                       Show database totals");
        Console.WriteLine();
        Console.WriteLine("Run without arguments to start the web app.");
    }
}
