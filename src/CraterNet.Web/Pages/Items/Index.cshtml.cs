using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Items;

public sealed class IndexModel(ItemService items, CompanyService companies) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    public Company Company { get; private set; } = new();
    public IReadOnlyList<Item> Items { get; private set; } = [];
    public string? Flash { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Flash = TempData["Flash"] as string;
        Company = await companies.GetAsync(cancellationToken);
        Items = await items.ListAsync(Search, cancellationToken);
    }
}
