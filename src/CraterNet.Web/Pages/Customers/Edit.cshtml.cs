using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Customers;

public sealed class EditModel(CustomerService customers, CompanyService companies, CurrencyService currencies) : PageModel
{
    [BindProperty]
    public CustomerEditModel Form { get; set; } = new();

    public Company Company { get; private set; } = new();
    public IReadOnlyList<CurrencyOption> Currencies { get; private set; } = [];
    public string? ErrorMessage { get; set; }

    public bool IsNew => Form.Id == 0;

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        ErrorMessage = TempData["Error"] as string;
        Company = await companies.GetAsync(cancellationToken);
        Currencies = await currencies.ListAsync(cancellationToken);

        if (id is null or 0)
        {
            Form.CurrencyCode = Company.CurrencyCode;
            return Page();
        }

        var customer = await customers.GetAsync(id.Value, cancellationToken);
        if (customer is null) return NotFound();

        Form = new CustomerEditModel
        {
            Id = customer.Id,
            Name = customer.Name,
            ContactName = customer.ContactName,
            Email = customer.Email,
            Phone = customer.Phone,
            BillingLine1 = customer.BillingLine1,
            BillingLine2 = customer.BillingLine2,
            BillingCity = customer.BillingCity,
            BillingState = customer.BillingState,
            BillingZip = customer.BillingZip,
            BillingCountry = customer.BillingCountry,
            ShippingLine1 = customer.ShippingLine1,
            ShippingLine2 = customer.ShippingLine2,
            ShippingCity = customer.ShippingCity,
            ShippingState = customer.ShippingState,
            ShippingZip = customer.ShippingZip,
            ShippingCountry = customer.ShippingCountry,
            Notes = customer.Notes,
            CurrencyCode = customer.CurrencyCode
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Company = await companies.GetAsync(cancellationToken);
        Currencies = await currencies.ListAsync(cancellationToken);
        if (!ModelState.IsValid) return Page();

        var wasNew = Form.Id == 0;
        await customers.SaveAsync(Form, cancellationToken);
        TempData["Flash"] = wasNew ? "Customer added." : "Customer saved.";
        return RedirectToPage("/Customers/Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, CancellationToken cancellationToken)
    {
        var (ok, error) = await customers.DeleteAsync(id, cancellationToken);
        if (!ok)
        {
            TempData["Error"] = error;
            return RedirectToPage("/Customers/Edit", new { id });
        }

        TempData["Flash"] = "Customer deleted.";
        return RedirectToPage("/Customers/Index");
    }
}
