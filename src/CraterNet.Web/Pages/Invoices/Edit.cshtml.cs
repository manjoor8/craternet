using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Invoices;

public sealed class EditModel(
    InvoiceService invoices,
    CustomerService customers,
    CompanyService companies,
    ItemService items,
    CurrencyService currencies) : PageModel
{
    [BindProperty]
    public InvoiceEditModel Form { get; set; } = new();

    public Company Company { get; private set; } = new();
    public IReadOnlyList<Customer> CustomerList { get; private set; } = [];
    public IReadOnlyList<Item> Catalog { get; private set; } = [];
    public IReadOnlyList<CurrencyOption> Currencies { get; private set; } = [];
    public string NextNumber { get; private set; } = "";
    public string? ErrorMessage { get; set; }
    public string? Flash { get; private set; }

    public bool IsNew => Form.Id == 0;

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        Flash = TempData["Flash"] as string;
        await LoadLookupsAsync(cancellationToken);

        if (id is null or 0)
        {
            Form = new InvoiceEditModel
            {
                InvoiceDate = DateTime.Today,
                DueDate = DateTime.Today.AddDays(14),
                Status = "Draft",
                Notes = Company.DefaultNotes,
                CurrencyCode = Company.CurrencyCode,
                Lines = [new InvoiceLineEditModel { Quantity = 1 }]
            };
            NextNumber = await invoices.PeekNextNumberAsync(Form.InvoiceDate, cancellationToken);
            return Page();
        }

        var invoice = await invoices.GetAsync(id.Value, cancellationToken);
        if (invoice is null) return NotFound();

        Form = new InvoiceEditModel
        {
            Id = invoice.Id,
            InvoiceNumber = invoice.InvoiceNumber,
            InvoiceDate = invoice.InvoiceDate,
            DueDate = invoice.DueDate,
            ReferenceNumber = invoice.ReferenceNumber,
            Status = invoice.Status,
            CustomerId = invoice.CustomerId,
            Notes = invoice.Notes,
            DiscountType = invoice.DiscountType,
            DiscountValue = invoice.DiscountValue,
            CurrencyCode = invoice.CurrencyCode,
            Lines = invoice.Lines.Select(line => new InvoiceLineEditModel
            {
                Id = line.Id,
                Name = line.Name,
                Description = line.Description,
                Unit = line.Unit,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                DiscountPercent = line.DiscountPercent,
                TaxPercent = line.TaxPercent,
                LineTotal = line.LineTotal,
                ItemId = line.ItemId
            }).ToList()
        };

        if (Form.Lines.Count == 0)
        {
            Form.Lines.Add(new InvoiceLineEditModel { Quantity = 1 });
        }

        NextNumber = invoice.InvoiceNumber;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadLookupsAsync(cancellationToken);
        NextNumber = string.IsNullOrWhiteSpace(Form.InvoiceNumber)
            ? await invoices.PeekNextNumberAsync(Form.InvoiceDate, cancellationToken)
            : Form.InvoiceNumber!;

        Form.Lines ??= [];

        if (Form.CustomerId <= 0)
        {
            ModelState.AddModelError("Form.CustomerId", "Choose a customer.");
        }

        if (Form.DueDate.Date < Form.InvoiceDate.Date)
        {
            ModelState.AddModelError("Form.DueDate", "The due date cannot be before the invoice date.");
        }

        if (Form.Lines.All(line => string.IsNullOrWhiteSpace(line.Name)))
        {
            ModelState.AddModelError(string.Empty, "Add at least one line item.");
        }

        if (Currencies.All(currency => !string.Equals(currency.Code, Form.CurrencyCode, StringComparison.OrdinalIgnoreCase)))
        {
            ModelState.AddModelError("Form.CurrencyCode", "Choose a currency.");
        }

        if (!ModelState.IsValid) return Page();

        try
        {
            var wasNew = Form.Id == 0;
            var id = await invoices.SaveAsync(Form, cancellationToken);
            TempData["Flash"] = wasNew ? "Invoice created." : "Invoice saved.";
            return RedirectToPage("/Invoices/View", new { id });
        }
        catch (InvalidOperationException ex)
        {
            ErrorMessage = ex.Message;
            return Page();
        }
    }

    private async Task LoadLookupsAsync(CancellationToken cancellationToken)
    {
        Company = await companies.GetAsync(cancellationToken);
        CustomerList = await customers.ListAsync(cancellationToken: cancellationToken);
        Catalog = await items.ListAsync(cancellationToken: cancellationToken);
        Currencies = await currencies.ListAsync(cancellationToken);
    }
}
