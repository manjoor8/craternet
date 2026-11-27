using System.ComponentModel.DataAnnotations;

namespace CraterNet.Web.Models;

public sealed class InvoiceEditModel
{
    public int Id { get; set; }

    [StringLength(64)]
    [Display(Name = "Invoice number")]
    public string? InvoiceNumber { get; set; }

    [Display(Name = "Invoice date")]
    public DateTime InvoiceDate { get; set; } = DateTime.Today;

    [Display(Name = "Due date")]
    public DateTime DueDate { get; set; } = DateTime.Today;

    [StringLength(64)]
    [Display(Name = "Reference")]
    public string? ReferenceNumber { get; set; }

    public string Status { get; set; } = "Draft";

    [Range(1, int.MaxValue, ErrorMessage = "Choose a customer.")]
    [Display(Name = "Customer")]
    public int CustomerId { get; set; }

    public string? Notes { get; set; }

    [StringLength(8)]
    public string CurrencyCode { get; set; } = "INR";

    public string DiscountType { get; set; } = "fixed";

    [Range(0, 999999999999, ErrorMessage = "Discount must be zero or more.")]
    public decimal DiscountValue { get; set; }

    public List<InvoiceLineEditModel> Lines { get; set; } = new();
}

public sealed class InvoiceLineEditModel
{
    public int Id { get; set; }

    [StringLength(255)]
    public string? Name { get; set; }

    public string? Description { get; set; }

    [StringLength(64)]
    public string? Unit { get; set; }

    [Range(0, 999999999, ErrorMessage = "Quantity must be zero or more.")]
    public decimal Quantity { get; set; } = 1;

    [Range(0, 999999999999, ErrorMessage = "Price must be zero or more.")]
    public decimal UnitPrice { get; set; }

    [Range(0, 100, ErrorMessage = "Discount % must be between 0 and 100.")]
    public decimal DiscountPercent { get; set; }

    [Range(0, 100, ErrorMessage = "Tax % must be between 0 and 100.")]
    public decimal TaxPercent { get; set; }

    public decimal LineTotal { get; set; }

    public int? ItemId { get; set; }
}

public sealed class CustomerEditModel
{
    public int Id { get; set; }

    [Required, StringLength(255)]
    public string Name { get; set; } = "";

    [StringLength(255)]
    public string? ContactName { get; set; }

    [EmailAddress, StringLength(255)]
    public string? Email { get; set; }

    [StringLength(64)]
    public string? Phone { get; set; }

    public string? BillingLine1 { get; set; }
    public string? BillingLine2 { get; set; }
    public string? BillingCity { get; set; }
    public string? BillingState { get; set; }
    public string? BillingZip { get; set; }
    public string? BillingCountry { get; set; }
    public string? ShippingLine1 { get; set; }
    public string? ShippingLine2 { get; set; }
    public string? ShippingCity { get; set; }
    public string? ShippingState { get; set; }
    public string? ShippingZip { get; set; }
    public string? ShippingCountry { get; set; }
    public string? Notes { get; set; }

    [StringLength(8)]
    public string CurrencyCode { get; set; } = "INR";
}

public sealed class ItemEditModel
{
    public int Id { get; set; }

    [Required, StringLength(255)]
    public string Name { get; set; } = "";

    public string? Description { get; set; }

    [StringLength(64)]
    public string? Unit { get; set; }

    [Range(0, 999999999999)]
    public decimal UnitPrice { get; set; }
}

public sealed class CompanyEditModel
{
    [Required, StringLength(255)]
    public string Name { get; set; } = "";

    [EmailAddress, StringLength(255)]
    public string? Email { get; set; }

    [StringLength(64)]
    public string? Phone { get; set; }

    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Zip { get; set; }
    public string? Country { get; set; }
    public string? TaxId { get; set; }

    [Required, StringLength(8)]
    public string CurrencyCode { get; set; } = "INR";

    [Required, StringLength(8)]
    public string CurrencySymbol { get; set; } = "\u20B9";

    [Range(0, 4)]
    public int CurrencyDecimals { get; set; } = 2;

    [Required, StringLength(16)]
    public string InvoicePrefix { get; set; } = "INV";

    [Range(1, 999999)]
    public int InvoiceNextSequence { get; set; } = 1;

    public string? DefaultNotes { get; set; }

    [StringLength(64)]
    public string TaxLabel { get; set; } = "Tax";
}
