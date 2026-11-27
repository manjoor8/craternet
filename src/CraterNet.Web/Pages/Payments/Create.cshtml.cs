using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Payments;

public sealed class CreateModel(PaymentService payments, InvoiceService invoices, CompanyService companies, CurrencyService currencies) : PageModel
{
    [BindProperty]
    public int InvoiceId { get; set; }

    [BindProperty]
    public DateTime PaymentDate { get; set; } = DateTime.Today;

    [BindProperty]
    public decimal Amount { get; set; }

    [BindProperty]
    public string? Method { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    public Company Company { get; private set; } = new();
    public IReadOnlyList<Invoice> OpenInvoices { get; private set; } = [];
    public IReadOnlyList<CurrencyTotal> CurrencyTotals { get; private set; } = [];
    public IReadOnlyList<string> Methods { get; private set; } = [];
    public string SelectedCurrencyCode { get; private set; } = "";
    public string? Error { get; set; }

    public async Task OnGetAsync(int? invoiceId, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        var selected = OpenInvoices.FirstOrDefault(invoice => invoice.Id == invoiceId)
                       ?? OpenInvoices.FirstOrDefault();

        if (selected is not null)
        {
            InvoiceId = selected.Id;
            Amount = selected.DueAmount;
            SelectedCurrencyCode = selected.CurrencyCode;
        }
        else
        {
            SelectedCurrencyCode = Company.CurrencyCode;
        }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        SelectedCurrencyCode = OpenInvoices.FirstOrDefault(invoice => invoice.Id == InvoiceId)?.CurrencyCode
                               ?? Company.CurrencyCode;

        if (InvoiceId <= 0)
        {
            Error = "Choose the invoice this payment belongs to.";
            return Page();
        }

        if (Amount <= 0)
        {
            Error = "Enter the amount received (greater than zero).";
            return Page();
        }

        try
        {
            await payments.AddAsync(InvoiceId, PaymentDate, Amount, Method, Notes, cancellationToken);
            TempData["Flash"] = "Payment recorded.";
            return RedirectToPage("/Invoices/View", new { id = InvoiceId });
        }
        catch (InvalidOperationException ex)
        {
            Error = ex.Message;
            return Page();
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Company = await companies.GetAsync(cancellationToken);
        OpenInvoices = await invoices.ListOutstandingAsync(cancellationToken);
        CurrencyTotals = (await currencies.TotalsAsync(cancellationToken)).Where(total => total.OpenCount > 0).ToList();
        Methods = await payments.MethodsAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(Method)) Method = Methods.FirstOrDefault();
        if (PaymentDate == default) PaymentDate = DateTime.Today;
    }
}
