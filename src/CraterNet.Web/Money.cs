using System.Globalization;
using CraterNet.Web.Models;

namespace CraterNet.Web;

public static class Money
{
    public static string Format(Company company, decimal value) =>
        Format(company.CurrencySymbol, value, company.CurrencyDecimals);

    public static string Format(Invoice invoice, decimal value) =>
        Format(invoice.CurrencySymbol, value, invoice.CurrencyDecimals);

    public static string Format(Customer customer, decimal value) =>
        Format(customer.CurrencySymbol, value, customer.CurrencyDecimals);

    public static string Format(Payment payment, decimal value) =>
        Format(payment.CurrencySymbol, value, payment.CurrencyDecimals);

    public static string Format(CurrencyInfo currency, decimal value) =>
        Format(currency.Symbol, value, currency.Decimals);

    public static string Format(string symbol, decimal value, int decimals = 2)
    {
        var text = value.ToString("N" + Math.Clamp(decimals, 0, 4).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return symbol + text;
    }
}
