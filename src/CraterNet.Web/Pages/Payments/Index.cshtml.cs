using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Payments;

public sealed class IndexModel(PaymentService payments, CompanyService companies) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Customer { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? To { get; set; }

    public Company Company { get; private set; } = new();
    public IReadOnlyList<Payment> Payments { get; private set; } = [];
    public string TotalText { get; private set; } = "";
    public string? Flash { get; private set; }
    public string? Notice { get; private set; }

    public bool HasFilters => !string.IsNullOrWhiteSpace(Customer) || From is not null || To is not null;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Flash = TempData["Flash"] as string;

        if (From is not null && To is not null && From > To)
        {
            (From, To) = (To, From);
            Notice = "The start date was after the end date, so the range was swapped.";
        }

        Company = await companies.GetAsync(cancellationToken);
        Payments = await payments.ListAsync(Customer, From, To, cancellationToken);

        TotalText = string.Join(" · ", Payments
            .GroupBy(payment => payment.CurrencyCode)
            .Select(group => Money.Format(
                new CurrencyInfo(group.Key, group.First().CurrencySymbol, group.First().CurrencyDecimals),
                group.Sum(payment => payment.Amount))));
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, CancellationToken cancellationToken)
    {
        await payments.DeleteAsync(id, cancellationToken);
        TempData["Flash"] = "Payment deleted.";

        return RedirectToPage("/Payments/Index", new
        {
            customer = Customer,
            from = From?.ToString("yyyy-MM-dd"),
            to = To?.ToString("yyyy-MM-dd")
        });
    }
}
