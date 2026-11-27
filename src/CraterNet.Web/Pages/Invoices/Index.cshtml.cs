using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Invoices;

public sealed class IndexModel(InvoiceService invoices, CompanyService companies, CurrencyService currencies) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Currency { get; set; }

    public Company Company { get; private set; } = new();
    public IReadOnlyList<Invoice> Invoices { get; private set; } = [];
    public IReadOnlyList<CurrencyTotal> CurrencyTotals { get; private set; } = [];

    public async Task<IActionResult> OnPostCloneAsync(int id, CancellationToken cancellationToken)
    {
        var newId = await invoices.CloneAsync(id, cancellationToken);
        TempData["Flash"] = "Invoice cloned as a draft — review the dates and amounts, then save.";
        return RedirectToPage("/Invoices/Edit", new { id = newId });
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Company = await companies.GetAsync(cancellationToken);
        CurrencyTotals = await currencies.TotalsAsync(cancellationToken);
        Invoices = await invoices.ListAsync(Search, Status, Currency, cancellationToken);
    }
}
