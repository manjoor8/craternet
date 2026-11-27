namespace CraterNet.Web.Models;

/// <summary>A currency snapshot: code, symbol and number of decimals used for display.</summary>
public readonly record struct CurrencyInfo(string Code, string Symbol, int Decimals)
{
    public static CurrencyInfo From(Company company) =>
        new(company.CurrencyCode, company.CurrencySymbol, company.CurrencyDecimals);

    public static CurrencyInfo From(Invoice invoice) =>
        new(invoice.CurrencyCode, invoice.CurrencySymbol, invoice.CurrencyDecimals);

    public static CurrencyInfo From(Customer customer) =>
        new(customer.CurrencyCode, customer.CurrencySymbol, customer.CurrencyDecimals);
}

/// <summary>A row of the currencies table.</summary>
public sealed class CurrencyOption
{
    public string Code { get; set; } = "INR";
    public string Name { get; set; } = "";
    public string Symbol { get; set; } = "\u20B9";
    public int Decimals { get; set; } = 2;

    public CurrencyInfo ToInfo() => new(Code, Symbol, Decimals);
}
