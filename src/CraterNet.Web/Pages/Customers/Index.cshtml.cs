using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Customers;

public sealed class IndexModel(CustomerService customers, CompanyService companies) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    public Company Company { get; private set; } = new();
    public IReadOnlyList<Customer> Customers { get; private set; } = [];
    public string? Flash { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Flash = TempData["Flash"] as string;
        Error = TempData["Error"] as string;
        Company = await companies.GetAsync(cancellationToken);
        Customers = await customers.ListAsync(Search, cancellationToken);
    }
}
