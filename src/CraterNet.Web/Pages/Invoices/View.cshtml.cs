using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Invoices;

public sealed class ViewModel(InvoiceService invoices, CustomerService customers, CompanyService companies, PaymentService payments) : PageModel
{
    public Company Company { get; private set; } = new();
    public Invoice Invoice { get; private set; } = new();
    public Customer? Customer { get; private set; }
    public IReadOnlyList<string> Methods { get; private set; } = [];
    public string? Flash { get; private set; }
    public string? Error { get; private set; }

    [BindProperty]
    public PaymentInput Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        Flash = TempData["Flash"] as string;
        Error = TempData["Error"] as string;

        var invoice = await invoices.GetAsync(id, cancellationToken);
        if (invoice is null) return NotFound();

        Invoice = invoice;
        Company = await companies.GetAsync(cancellationToken);
        Customer = await customers.GetAsync(invoice.CustomerId, cancellationToken);
        Methods = await payments.MethodsAsync(cancellationToken);

        Input.PaymentDate = DateTime.Today;
        Input.Amount = invoice.DueAmount > 0 ? invoice.DueAmount : 0;
        Input.Method = Methods.FirstOrDefault();
        return Page();
    }

    public async Task<IActionResult> OnPostAddPaymentAsync(int id, CancellationToken cancellationToken)
    {
        try
        {
            if (Input.Amount <= 0) throw new InvalidOperationException("Enter a payment amount greater than zero.");
            await payments.AddAsync(id, Input.PaymentDate, Input.Amount, Input.Method, Input.Notes, cancellationToken);
            TempData["Flash"] = "Payment recorded.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToPage("/Invoices/View", new { id });
    }

    public async Task<IActionResult> OnPostDeletePaymentAsync(int id, int paymentId, CancellationToken cancellationToken)
    {
        await payments.DeleteAsync(paymentId, cancellationToken);
        TempData["Flash"] = "Payment deleted.";
        return RedirectToPage("/Invoices/View", new { id });
    }

    public async Task<IActionResult> OnPostStatusAsync(int id, string status, CancellationToken cancellationToken)
    {
        var applied = await invoices.SetStatusAsync(id, status, cancellationToken);
        TempData["Flash"] = $"Status changed to {applied}.";
        return RedirectToPage("/Invoices/View", new { id });
    }

    public async Task<IActionResult> OnPostCloneAsync(int id, CancellationToken cancellationToken)
    {
        try
        {
            var newId = await invoices.CloneAsync(id, cancellationToken);
            TempData["Flash"] = "Invoice cloned as a draft — review the dates and amounts, then save.";
            return RedirectToPage("/Invoices/Edit", new { id = newId });
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("/Invoices/View", new { id });
        }
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, CancellationToken cancellationToken)
    {
        await invoices.DeleteAsync(id, cancellationToken);
        TempData["Flash"] = "Invoice deleted.";
        return RedirectToPage("/Invoices/Index");
    }

    public sealed class PaymentInput
    {
        public DateTime PaymentDate { get; set; } = DateTime.Today;
        public decimal Amount { get; set; }
        public string? Method { get; set; }
        public string? Notes { get; set; }
    }
}
