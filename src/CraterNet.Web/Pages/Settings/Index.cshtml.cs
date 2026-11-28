using System.Security.Claims;
using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Settings;

public sealed class IndexModel(CompanyService companies, AuthService auth, InvoiceService invoices, Data.Db db) : PageModel
{
    [BindProperty]
    public CompanyEditModel Form { get; set; } = new();

    [BindProperty]
    public PasswordModel Password { get; set; } = new();

    public string? Flash { get; private set; }
    public string? Error { get; private set; }
    public string Database { get; private set; } = "";
    public int InvoiceCount { get; private set; }
    public string Build { get; private set; } = "unknown";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Flash = TempData["Flash"] as string;
        Error = TempData["Error"] as string;
        await LoadAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostSaveAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(Form.Name)) ModelState.AddModelError("Form.Name", "Enter a business name.");
        if (string.IsNullOrWhiteSpace(Form.CurrencyCode)) ModelState.AddModelError("Form.CurrencyCode", "Enter a currency code.");
        if (string.IsNullOrWhiteSpace(Form.CurrencySymbol)) Form.CurrencySymbol = Form.CurrencyCode;
        if (Form.CurrencyDecimals is < 0 or > 4) ModelState.AddModelError("Form.CurrencyDecimals", "Use 0 to 4 decimals.");
        if (Form.InvoiceNextSequence < 1) Form.InvoiceNextSequence = 1;

        if (!ModelState.IsValid) return Page();

        var company = new Company
        {
            Id = 1,
            Name = Form.Name.Trim(),
            Email = Form.Email,
            Phone = Form.Phone,
            AddressLine1 = Form.AddressLine1,
            AddressLine2 = Form.AddressLine2,
            City = Form.City,
            State = Form.State,
            Zip = Form.Zip,
            Country = Form.Country,
            TaxId = Form.TaxId,
            CurrencyCode = Form.CurrencyCode.Trim(),
            CurrencySymbol = Form.CurrencySymbol.Trim(),
            CurrencyDecimals = Form.CurrencyDecimals,
            InvoicePrefix = Form.InvoicePrefix.Trim(),
            InvoiceNextSequence = Form.InvoiceNextSequence,
            DefaultNotes = Form.DefaultNotes,
            TaxLabel = string.IsNullOrWhiteSpace(Form.TaxLabel) ? "Tax" : Form.TaxLabel.Trim()
        };

        var existing = await companies.GetAsync(cancellationToken);
        company.Id = existing.Id;

        await companies.SaveAsync(company, cancellationToken);
        TempData["Flash"] = "Settings saved.";
        return RedirectToPage("/Settings/Index");
    }

    public async Task<IActionResult> OnPostPasswordAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        if (string.IsNullOrEmpty(Password.Current) || string.IsNullOrEmpty(Password.NewPassword))
        {
            Error = "Fill in the current and new password.";
            return Page();
        }

        if (!string.Equals(Password.NewPassword, Password.Confirm, StringComparison.Ordinal))
        {
            Error = "The new passwords do not match.";
            return Page();
        }

        var userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : 0;
        var (ok, message) = await auth.ChangePasswordAsync(userId, Password.Current, Password.NewPassword, cancellationToken);
        if (!ok)
        {
            Error = message;
            return Page();
        }

        TempData["Flash"] = "Password updated.";
        return RedirectToPage("/Settings/Index");
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var company = await companies.GetAsync(cancellationToken);
        Database = db.DisplayTarget();
        var candidates = new[]
        {
            typeof(AppState).Assembly.Location,
            Path.Combine(AppContext.BaseDirectory, "wwwroot", "css", "site.css")
        };
        var newest = candidates
            .Where(path => !string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
            .Select(System.IO.File.GetLastWriteTime)
            .DefaultIfEmpty(DateTime.MinValue)
            .Max();
        Build = newest == DateTime.MinValue ? "unknown" : newest.ToString("yyyy-MM-dd HH:mm");
        InvoiceCount = (await invoices.StatsAsync(company.CurrencyCode, cancellationToken)).InvoiceCount;

        // Keep whatever the user typed when the page is redisplayed after a validation error.
        if (Form.Name.Length == 0)
        {
            Form = new CompanyEditModel
            {
                Name = company.Name,
                Email = company.Email,
                Phone = company.Phone,
                AddressLine1 = company.AddressLine1,
                AddressLine2 = company.AddressLine2,
                City = company.City,
                State = company.State,
                Zip = company.Zip,
                Country = company.Country,
                TaxId = company.TaxId,
                CurrencyCode = company.CurrencyCode,
                CurrencySymbol = company.CurrencySymbol,
                CurrencyDecimals = company.CurrencyDecimals,
                InvoicePrefix = company.InvoicePrefix,
                InvoiceNextSequence = company.InvoiceNextSequence,
                DefaultNotes = company.DefaultNotes,
                TaxLabel = company.TaxLabel
            };
        }
    }

    public sealed class PasswordModel
    {
        public string? Current { get; set; }
        public string? NewPassword { get; set; }
        public string? Confirm { get; set; }
    }
}
