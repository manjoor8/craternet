namespace CraterNet.Web.Models;

public sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "My Company";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Zip { get; set; }
    public string? Country { get; set; }
    public string? TaxId { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public string CurrencySymbol { get; set; } = "\u20B9";
    public int CurrencyDecimals { get; set; } = 2;
    public string InvoicePrefix { get; set; } = "INV";
    public int InvoiceNextSequence { get; set; } = 1;
    public string? DefaultNotes { get; set; }
    public string TaxLabel { get; set; } = "Tax";

    /// <summary>"City, State, PIN" on a single line, skipping empty parts.</summary>
    public string CityStateZip =>
        string.Join(", ", new[] { City, State, Zip }.Where(part => !string.IsNullOrWhiteSpace(part)));

    public string AddressOneLine
    {
        get
        {
            var parts = new[] { AddressLine1, AddressLine2, City, State, Zip, Country }
                .Where(p => !string.IsNullOrWhiteSpace(p));
            return string.Join(", ", parts);
        }
    }
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? ContactName { get; set; }
    public string? Email { get; set; }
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
    public string CurrencyCode { get; set; } = "INR";
    public string CurrencySymbol { get; set; } = "\u20B9";
    public int CurrencyDecimals { get; set; } = 2;
    public int? LegacyId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Number of invoices, filled by list queries.</summary>
    public int InvoiceCount { get; set; }

    /// <summary>Total still due across invoices in the customer's currency, filled by list queries.</summary>
    public decimal Outstanding { get; set; }

    /// <summary>Number of open invoices in a different currency, filled by list queries.</summary>
    public int OtherCurrencyCount { get; set; }

    /// <summary>"City, State, PIN" for the billing address, on one line.</summary>
    public string BillingCityStatePin =>
        string.Join(", ", new[] { BillingCity, BillingState, BillingZip }.Where(part => !string.IsNullOrWhiteSpace(part)));

    /// <summary>"City, State, PIN" for the shipping address, on one line.</summary>
    public string ShippingCityStatePin =>
        string.Join(", ", new[] { ShippingCity, ShippingState, ShippingZip }.Where(part => !string.IsNullOrWhiteSpace(part)));

    public IReadOnlyList<string> BillingLines =>
        BuildAddressLines(BillingLine1, BillingLine2, BillingCity, BillingState, BillingZip, BillingCountry);

    public IReadOnlyList<string> ShippingLines =>
        BuildAddressLines(ShippingLine1, ShippingLine2, ShippingCity, ShippingState, ShippingZip, ShippingCountry);

    /// <summary>Street lines, then "City, State, PIN" on one line, then the country.</summary>
    private static IReadOnlyList<string> BuildAddressLines(
        string? line1, string? line2, string? city, string? state, string? zip, string? country)
    {
        var lines = new List<string>(4);

        if (!string.IsNullOrWhiteSpace(line1)) lines.Add(line1.Trim());
        if (!string.IsNullOrWhiteSpace(line2)) lines.Add(line2.Trim());

        var locality = string.Join(", ", new[] { city, state, zip }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part!.Trim()));

        if (locality.Length > 0) lines.Add(locality);
        if (!string.IsNullOrWhiteSpace(country)) lines.Add(country.Trim());

        return lines;
    }
}

public sealed class Item
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Unit { get; set; }
    public decimal UnitPrice { get; set; }
    public int? LegacyId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Invoice
{
    public int Id { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public DateTime InvoiceDate { get; set; }
    public DateTime DueDate { get; set; }
    public string? ReferenceNumber { get; set; }
    public string Status { get; set; } = "Draft";
    public int CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerEmail { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public string CurrencySymbol { get; set; } = "\u20B9";
    public int CurrencyDecimals { get; set; } = 2;
    public decimal SubTotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public string DiscountType { get; set; } = "fixed";
    public decimal DiscountValue { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal DueAmount { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int? LegacyId { get; set; }

    public List<InvoiceLine> Lines { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();

    /// <summary>paid / partial / unpaid / overdue</summary>
    public string PaymentState
    {
        get
        {
            if (Total > 0 && PaidAmount >= Total - 0.005m) return "paid";
            if (PaidAmount > 0) return "partial";
            if (Status != "Draft" && DueDate.Date < DateTime.Today) return "overdue";
            return "unpaid";
        }
    }

    public string PaymentStateLabel => PaymentState switch
    {
        "paid" => "Paid",
        "partial" => "Partially paid",
        "overdue" => "Overdue",
        _ => "Unpaid"
    };

    /// <summary>Badge shown in lists: drafts stay drafts, everything else shows the payment state.</summary>
    public string BadgeClass => Status == "Draft" ? "draft" : PaymentState;

    public string BadgeText => Status == "Draft" ? "Draft" : PaymentStateLabel;
}

public sealed class InvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Unit { get; set; }
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal TaxPercent { get; set; }
    public decimal LineTotal { get; set; }
    public int SortOrder { get; set; }
    public int? ItemId { get; set; }
    public int? LegacyId { get; set; }
}

public sealed class Payment
{
    public int Id { get; set; }
    public string PaymentNumber { get; set; } = "";
    public DateTime PaymentDate { get; set; }
    public int? InvoiceId { get; set; }
    public int? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? InvoiceNumber { get; set; }
    public decimal Amount { get; set; }
    public string? Method { get; set; }
    public string? Notes { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public string CurrencySymbol { get; set; } = "\u20B9";
    public int CurrencyDecimals { get; set; } = 2;
    public DateTime CreatedAt { get; set; }
    public int? LegacyId { get; set; }
}

public sealed class AppUser
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string? DisplayName { get; set; }
    public DateTime CreatedAt { get; set; }
}
