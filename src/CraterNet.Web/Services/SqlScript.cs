using System.Text;
using System.Text.RegularExpressions;

namespace CraterNet.Web.Services;

/// <summary>
/// Minimal splitter for MySQL/MariaDB dump files: understands quoted strings,
/// backslash escapes, line comments and block comments, and returns one statement per item.
/// </summary>
internal static partial class SqlScript
{
    [GeneratedRegex(@"^\s*([A-Za-z]+)")]
    private static partial Regex FirstKeyword();

    public static IEnumerable<string> SplitStatements(string sql)
    {
        var buffer = new StringBuilder();
        var i = 0;

        while (i < sql.Length)
        {
            var c = sql[i];

            if (c is '\'' or '"' or '`')
            {
                var quote = c;
                buffer.Append(c);
                i++;
                while (i < sql.Length)
                {
                    var d = sql[i];
                    if (d == '\\' && i + 1 < sql.Length)
                    {
                        buffer.Append(d).Append(sql[i + 1]);
                        i += 2;
                        continue;
                    }

                    if (d == quote)
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == quote)
                        {
                            buffer.Append(quote).Append(quote);
                            i += 2;
                            continue;
                        }

                        buffer.Append(d);
                        i++;
                        break;
                    }

                    buffer.Append(d);
                    i++;
                }

                continue;
            }

            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n') i++;
                continue;
            }

            if (c == '#')
            {
                while (i < sql.Length && sql[i] != '\n') i++;
                continue;
            }

            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/')) i++;
                i = Math.Min(i + 2, sql.Length);
                continue;
            }

            if (c == ';')
            {
                var statement = buffer.ToString().Trim();
                if (statement.Length > 0) yield return statement;
                buffer.Clear();
                i++;
                continue;
            }

            buffer.Append(c);
            i++;
        }

        var last = buffer.ToString().Trim();
        if (last.Length > 0) yield return last;
    }

    /// <summary>Only schema and data statements matter when restoring a backup.</summary>
    public static bool ShouldExecute(string statement)
    {
        var match = FirstKeyword().Match(statement);
        if (!match.Success) return false;

        var keyword = match.Groups[1].Value.ToUpperInvariant();
        return keyword is "CREATE" or "INSERT" or "ALTER" or "DROP" or "REPLACE";
    }
}
