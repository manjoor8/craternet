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

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<SchemaInitializer>().EnsureAsync();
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
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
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