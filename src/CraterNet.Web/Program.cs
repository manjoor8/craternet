using CraterNet.Web;
using Dapper;
using CraterNet.Web.Data;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;

Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;

var cliArgs = args;
var builder = WebApplication.CreateBuilder(cliArgs);

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/Error");
});

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.LogoutPath = "/Logout";
        options.AccessDeniedPath = "/Login";
        options.Cookie.Name = "craternet.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();

builder.Services.AddSingleton<Db>();
builder.Services.AddSingleton<AppState>();
builder.Services.AddScoped<SchemaInitializer>();
builder.Services.AddScoped<CompanyService>();
builder.Services.AddScoped<CurrencyService>();
builder.Services.AddScoped<CustomerService>();
builder.Services.AddScoped<ItemService>();
builder.Services.AddScoped<InvoiceService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<LegacyImporter>();
builder.Services.AddScoped<DatabaseBackupService>();

var app = builder.Build();

var appState = app.Services.GetRequiredService<AppState>();
try
{
    var databaseTarget = app.Services.GetRequiredService<Db>().Builder();
    app.Logger.LogInformation(
        "CraterNet starting - environment {Environment}, content root {ContentRoot}, database {Server}:{Port}/{Database}",
        app.Environment.EnvironmentName, app.Environment.ContentRootPath,
        databaseTarget.Server, databaseTarget.Port, databaseTarget.Database);

    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<SchemaInitializer>().EnsureAsync();
    app.Logger.LogInformation("Database ready.");
}
catch (Exception ex)
{
    // Do not crash the worker process: surface the real reason in the browser and on /health.
    appState.DatabaseError = ex.Message;
    app.Logger.LogError(ex, "Database initialisation failed");
}

if (IsCliCommand(cliArgs))
{
    try
    {
        Environment.ExitCode = await Cli.RunAsync(app.Services, cliArgs);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        if (ex.InnerException is not null) Console.Error.WriteLine($"       {ex.InnerException.Message}");
        Environment.ExitCode = 1;
    }

    return;
}

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();

// While the database is unreachable, replace every page with a readable diagnosis
// instead of letting IIS show its generic 500 page.
app.Use(async (context, next) =>
{
    if (appState.DatabaseError is null || context.Request.Path.StartsWithSegments("/health"))
    {
        await next();
        return;
    }

    // Retry occasionally so starting the database later fixes the site without recycling the pool.
    if (DateTime.UtcNow - appState.LastAttemptUtc > TimeSpan.FromSeconds(10))
    {
        appState.LastAttemptUtc = DateTime.UtcNow;
        try
        {
            await context.RequestServices.GetRequiredService<SchemaInitializer>()
                .EnsureAsync(context.RequestAborted);
            appState.DatabaseError = null;
        }
        catch (Exception ex)
        {
            appState.DatabaseError = ex.Message;
        }
    }

    if (appState.DatabaseError is null)
    {
        await next();
        return;
    }

    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.WriteAsync(Diagnostics.Page(appState.DatabaseError, context.RequestServices));
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();

var buildStamp = BuildStamp();

app.MapGet("/health", async (IServiceProvider services) =>
{
    try
    {
        var database = services.GetRequiredService<Db>();
        await using var connection = await database.OpenAsync();
        await connection.ExecuteScalarAsync<string>("SELECT VERSION()");
        return Results.Json(new { status = "ok", database = database.Builder().Database, build = buildStamp });
    }
    catch (Exception ex)
    {
        return Results.Json(
            new { status = "error", error = ex.Message, build = buildStamp },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.Run();
/// <summary>
/// Only the known verbs switch the app into command-line mode. Anything else — for example
/// <c>--urls</c>, <c>--environment</c> or args supplied by a host — must start the web server.
/// </summary>
static bool IsCliCommand(string[] arguments)
{
    if (arguments.Length == 0) return false;

    var command = arguments[0].Trim().ToLowerInvariant();
    return command is "import" or "reset-password" or "info";
}
static string BuildStamp()
{
    // newest of the assembly and the stylesheet, so CSS-only deployments also show a new stamp
    var candidates = new[]
    {
        typeof(AppState).Assembly.Location,
        Path.Combine(AppContext.BaseDirectory, "wwwroot", "css", "site.css")
    };

    var newest = candidates
        .Where(path => !string.IsNullOrEmpty(path) && File.Exists(path))
        .Select(File.GetLastWriteTime)
        .DefaultIfEmpty(DateTime.MinValue)
        .Max();

    return newest == DateTime.MinValue ? "unknown" : newest.ToString("yyyy-MM-dd HH:mm");
}