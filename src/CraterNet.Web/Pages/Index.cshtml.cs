using System.Globalization;
using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages;

public sealed class IndexModel(InvoiceService invoices, CompanyService companies, CurrencyService currencies) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Currency { get; set; }

    public Company Company { get; private set; } = new();
    public DashboardStats Stats { get; private set; } = new();
    public IReadOnlyList<Invoice> Recent { get; private set; } = [];
    public IReadOnlyList<CurrencyTotal> CurrencyTotals { get; private set; } = [];
    public CurrencyInfo ActiveCurrency { get; private set; } = new("INR", "\u20B9", 2);

    public IReadOnlyList<CurrencyMetricRow> OutstandingRows { get; private set; } = [];
    public IReadOnlyList<CurrencyMetricRow> CollectedRows { get; private set; } = [];
    public IReadOnlyList<CurrencyMetricRow> InvoicedRows { get; private set; } = [];

    public LineChartModel TrendChart { get; private set; } = new();
    public ColumnChartModel AgingChart { get; private set; } = new();
    public RankedBarChartModel BalancesChart { get; private set; } = new();

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Company = await companies.GetAsync(cancellationToken);
        CurrencyTotals = await currencies.TotalsAsync(cancellationToken);

        var companyCurrency = CurrencyInfo.From(Company);
        var selected = CurrencyTotals.FirstOrDefault(total => string.Equals(total.Code, Currency, StringComparison.OrdinalIgnoreCase))
                       ?? CurrencyTotals.FirstOrDefault(total => string.Equals(total.Code, companyCurrency.Code, StringComparison.OrdinalIgnoreCase))
                       ?? CurrencyTotals.FirstOrDefault();

        ActiveCurrency = selected?.ToInfo() ?? companyCurrency;
        Currency = ActiveCurrency.Code;

        OutstandingRows = BuildRows(total => total.Due);
        CollectedRows = BuildRows(total => total.Paid);
        InvoicedRows = BuildRows(total => total.Invoiced);

        Stats = await invoices.StatsAsync(ActiveCurrency.Code, cancellationToken);
        Recent = (await invoices.ListAsync(null, null, null, cancellationToken)).Take(8).ToList();

        TrendChart = BuildTrend(await invoices.MonthlySeriesAsync(12, ActiveCurrency.Code, cancellationToken));
        AgingChart = BuildAging(await invoices.AgingAsync(ActiveCurrency.Code, cancellationToken));
        BalancesChart = BuildBalances(await invoices.TopOutstandingAsync(5, ActiveCurrency.Code, cancellationToken));
    }

    private LineChartModel BuildTrend(IReadOnlyList<MonthlyPoint> monthly)
    {
        var max = ChartMath.NiceMax(monthly.SelectMany(point => new[] { point.Invoiced, point.Collected })
            .DefaultIfEmpty(0m).Max());
        var slot = monthly.Count > 0 ? 100d / monthly.Count : 100d;

        var points = new List<LineChartPoint>(monthly.Count);
        for (var index = 0; index < monthly.Count; index++)
        {
            var month = monthly[index];
            var title = month.Month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

            points.Add(new LineChartPoint
            {
                Label = month.Month.ToString("MMM", CultureInfo.InvariantCulture),
                X = (index + 0.5) * slot,
                YA = ChartMath.TopPercent(month.Invoiced, max),
                YB = ChartMath.TopPercent(month.Collected, max),
                A = month.Invoiced,
                B = month.Collected,
                TooltipTitle = title,
                TooltipA = Money.Format(ActiveCurrency, month.Invoiced),
                TooltipB = Money.Format(ActiveCurrency, month.Collected),
                AriaLabel = string.Format(CultureInfo.InvariantCulture,
                    "{0}: invoiced {1}, collected {2}", title,
                    Money.Format(ActiveCurrency, month.Invoiced), Money.Format(ActiveCurrency, month.Collected))
            });
        }

        return new LineChartModel
        {
            Title = "Invoiced vs collected",
            Subtitle = $"Last 12 months · {ActiveCurrency.Code}",
            SeriesAName = "Invoiced",
            SeriesBName = "Collected",
            Wide = true,
            AxisTop = ChartMath.Compact(ActiveCurrency, max),
            AxisMid = ChartMath.Compact(ActiveCurrency, max / 2),
            AxisBottom = ChartMath.Compact(ActiveCurrency, 0),
            SlotWidth = slot,
            PolylineA = string.Join(" ", points.Select(point => $"{ChartMath.Number(point.X)},{ChartMath.Number(point.YA)}")),
            PolylineB = string.Join(" ", points.Select(point => $"{ChartMath.Number(point.X)},{ChartMath.Number(point.YB)}")),
            Points = points,
            EmptyMessage = $"No invoices or payments in {ActiveCurrency.Code} over the last 12 months.",
            EmptyActionText = "New invoice",
            EmptyActionPage = "/Invoices/Edit",
            TableCaption = $"Invoiced and collected by month ({ActiveCurrency.Code})"
        };
    }

    private ColumnChartModel BuildAging(IReadOnlyList<AgingBucket> aging)
    {
        var max = ChartMath.NiceMax(aging.Select(bucket => bucket.Amount).DefaultIfEmpty(0m).Max());

        var items = aging.Select(bucket => new ColumnChartItem
        {
            Label = ShortBucketLabel(bucket.Label),
            ValueText = ChartMath.Compact(ActiveCurrency, bucket.Amount),
            Tooltip = $"{Money.Format(ActiveCurrency, bucket.Amount)} · {Plural(bucket.InvoiceCount)}",
            AriaLabel = $"{bucket.Label}: {Money.Format(ActiveCurrency, bucket.Amount)} across {Plural(bucket.InvoiceCount)}",
            Value = bucket.Amount,
            Height = ChartMath.PercentOf(bucket.Amount, max),
            Emphasis = bucket.IsOldest && bucket.Amount > 0
        }).ToList();

        return new ColumnChartModel
        {
            Title = "Outstanding by age",
            Subtitle = $"Where unpaid {ActiveCurrency.Code} is sitting",
            AxisNote = max > 0 ? ChartMath.Compact(ActiveCurrency, max) : "",
            Items = items,
            EmptyMessage = $"Nothing outstanding in {ActiveCurrency.Code} — every invoice is paid.",
            TableCaption = $"Outstanding amount by age ({ActiveCurrency.Code})"
        };
    }

    private RankedBarChartModel BuildBalances(IReadOnlyList<CustomerDue> customers)
    {
        var max = customers.Select(customer => customer.Due).DefaultIfEmpty(0m).Max();

        var items = customers.Select(customer => new RankedBarItem
        {
            Label = customer.Name,
            ValueText = ChartMath.Compact(ActiveCurrency, customer.Due),
            Href = Url.Page("/Customers/Edit", new { id = customer.CustomerId }) ?? "#",
            Tooltip = $"{Plural(customer.InvoiceCount, "open invoice", "open invoices")} · {ActiveCurrency.Code}",
            AriaLabel = $"{customer.Name}: {Money.Format(ActiveCurrency, customer.Due)} due across {Plural(customer.InvoiceCount)}",
            Width = max > 0 ? Math.Max((double)(customer.Due / max) * 100d, 3d) : 0d
        }).ToList();

        return new RankedBarChartModel
        {
            Title = "Largest outstanding balances",
            Subtitle = $"Top 5 customers · {ActiveCurrency.Code}",
            Items = items,
            EmptyMessage = $"No outstanding {ActiveCurrency.Code} balances.",
            TableCaption = $"Outstanding balance by customer ({ActiveCurrency.Code})"
        };
    }

    /// <summary>One row per currency for a metric, active currency first.</summary>
    private IReadOnlyList<CurrencyMetricRow> BuildRows(Func<CurrencyTotal, decimal> selector) =>
        CurrencyTotals
            .Select(total => new CurrencyMetricRow(
                total.ToInfo(),
                selector(total),
                string.Equals(total.Code, ActiveCurrency.Code, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(row => row.IsActive)
            .ThenByDescending(row => row.Value)
            .ToList();

    private static string Plural(int count, string singular = "invoice", string plural = "invoices") =>
        count == 1 ? $"1 {singular}" : $"{count} {plural}";

    public sealed record CurrencyMetricRow(CurrencyInfo Currency, decimal Value, bool IsActive)
    {
        public string Code => Currency.Code;
    }

    private static string ShortBucketLabel(string label) => label switch
    {
        "Not yet due" => "Not due",
        "1–30 days" => "1–30d",
        "31–60 days" => "31–60d",
        "61–90 days" => "61–90d",
        "90+ days" => "90+d",
        _ => label
    };
}
