using System.Globalization;
using CraterNet.Web.Models;

namespace CraterNet.Web.Services;

public static class InvoiceMath
{
    public static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static InvoiceTotals Compute(IReadOnlyList<InvoiceLine> lines, string? discountType, decimal discountValue)
    {
        decimal netTotal = 0m, taxTotal = 0m;

        foreach (var line in lines)
        {
            var gross = Round(line.Quantity * line.UnitPrice);
            var lineDiscount = Round(gross * line.DiscountPercent / 100m);
            var net = gross - lineDiscount;
            var lineTax = Round(net * line.TaxPercent / 100m);
            line.LineTotal = net + lineTax;
            netTotal += net;
            taxTotal += lineTax;
        }

        var discount = discountType == "percent"
            ? Round(netTotal * discountValue / 100m)
            : Round(discountValue);

        if (discount < 0) discount = 0;
        if (discount > netTotal) discount = netTotal;

        var total = netTotal - discount + taxTotal;

        return new InvoiceTotals(Round(netTotal), discount, Round(taxTotal), Round(total));
    }

    public static string FormatNumber(string prefix, DateTime date, int sequence)
    {
        var safePrefix = string.IsNullOrWhiteSpace(prefix) ? "INV" : prefix.Trim();
        return string.Concat(safePrefix, "-", date.ToString("yyyy", CultureInfo.InvariantCulture), Math.Max(sequence, 1).ToString("000", CultureInfo.InvariantCulture));
    }
}

public readonly record struct InvoiceTotals(decimal SubTotal, decimal Discount, decimal Tax, decimal Total);
