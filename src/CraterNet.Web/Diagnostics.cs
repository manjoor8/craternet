using System.Net;
using System.Text.RegularExpressions;
using CraterNet.Web.Data;

namespace CraterNet.Web;

/// <summary>Renders a readable diagnosis when the app is up but the database is not.</summary>
public static class Diagnostics
{
    public static string Page(string error, IServiceProvider services)
    {
        Db? db = null;
        try { db = services.GetService<Db>(); } catch { /* invalid connection string */ }

        var builder = db?.Builder();
        var target = db is null ? "(connection string missing)" : db.DisplayTarget();
        var user = builder?.UserID ?? "(unknown)";
        var connectionText = builder is null ? "(missing)" : MaskPassword(builder.ConnectionString);

        var safeError = MaskPassword(error);

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <title>CraterNet — database not reachable</title>
            <style>
              body { margin: 0; background: #f4f6f8; color: #16202a;
                     font-family: "Segoe UI", system-ui, sans-serif; line-height: 1.5; }
              main { max-width: 760px; margin: 6vh auto; padding: 0 20px; }
              .card { background: #fff; border: 1px solid #e2e6ea; border-radius: 10px;
                      padding: 28px 32px; box-shadow: 0 1px 3px rgba(16,24,40,.08); }
              h1 { font-size: 1.45rem; margin: 0 0 6px; }
              p.lead { color: #5b6670; margin: 0 0 18px; }
              .badge { display: inline-block; background: #fdecea; color: #b42318;
                       border-radius: 999px; padding: 2px 10px; font-size: .75rem; font-weight: 700; }
              pre { background: #101828; color: #e6edf3; padding: 14px 16px; border-radius: 8px;
                    overflow-wrap: anywhere; white-space: pre-wrap; font-size: .82rem; margin: 0 0 18px; }
              table { border-collapse: collapse; width: 100%; font-size: .9rem; margin: 0 0 18px; }
              th, td { text-align: left; padding: 7px 0; border-bottom: 1px solid #eef1f4; vertical-align: top; }
              th { color: #5b6670; font-weight: 600; width: 170px; }
              code { font-family: ui-monospace, Consolas, monospace; font-size: .86rem; }
              ol { margin: 0; padding-left: 20px; font-size: .9rem; }
              li { margin-bottom: 6px; }
              .foot { color: #5b6670; font-size: .82rem; margin-top: 18px; }
            </style>
            </head>
            <body>
            <main>
              <div class="card">
                <span class="badge">503 — database unavailable</span>
                <h1>CraterNet is running, but it cannot reach its database</h1>
                <p class="lead">The web server started successfully. The error below happened while connecting, so IIS
                   shows only its generic 500 page — this page is the real cause.</p>
                <pre>{{WebUtility.HtmlEncode(safeError)}}</pre>
                <table>
                  <tr><th>Connection target</th><td><code>{{WebUtility.HtmlEncode(target)}}</code></td></tr>
                  <tr><th>Database user</th><td><code>{{WebUtility.HtmlEncode(user)}}</code></td></tr>
                  <tr><th>Connection string</th><td><code>{{WebUtility.HtmlEncode(connectionText)}}</code></td></tr>
                </table>
                <ol>
                  <li>Is MariaDB running on that host and port? <code>Get-Service *maria*</code> / <code>netstat -ano | findstr 3306</code></li>
                  <li>Does <code>appsettings.json</code> next to <code>CraterNet.Web.dll</code> hold the right server, port,
                      user, password and database name?</li>
                  <li><code>Server=host:3306</code> is not a supported shape for this driver — write
                      <code>Server=host;Port=3306</code>. The app now converts it automatically, but the log will
                      show a warning.</li>
                  <li>If the database does not exist yet, the configured user must be allowed to create it — or
                      create <code>craternet</code> manually and grant rights on it.</li>
                  <li>Remote database? Check the firewall and that the user is allowed from this host
                      (<code>'user'@'%'</code> rather than <code>'user'@'localhost'</code>).</li>
                  <li>“Unable to connect to any of the specified MySQL hosts” with <code>Server=localhost</code>?
                      Windows may resolve it to IPv6 (<code>::1</code>) while MariaDB listens on IPv4 only —
                      use <code>Server=127.0.0.1</code>.</li>
                </ol>
                <p class="foot">This page retries the connection every 10 seconds — start the database and refresh.
                   Machine-readable status: <a href="/health">/health</a>.
                   The same details are written to <code>logs\stdout_*.log</code> next to the application
                   when IIS stdout logging is enabled (the shipped <code>web.config</code> turns it on).</p>
              </div>
            </main>
            </body>
            </html>
            """;
    }
    private static string MaskPassword(string value) =>
        Regex.Replace(value, "(?i)password\\s*=\\s*(\"[^\"]*\"|'[^']*'|[^;]*)", "Password=***");
}