using System.Globalization;

namespace CraterNet.Web.Models;

/* ---------- chart view models (server-rendered, dependency-free SVG/CSS) ---------- */

public sealed class LineChartModel
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string SeriesAName { get; init; } = "";
    public string SeriesBName { get; init; } = "";
    public bool Wide { get; init; }
    public string AxisTop { get; init; } = "";
    public string AxisMid { get; init; } = "";
    public string AxisBottom { get; init; } = "";
    public double SlotWidth { get; init; } = 100;
    public string PolylineA { get; init; } = "";
    public string PolylineB { get; init; } = "";
    public string EmptyMessage { get; init; } = "";
    public string EmptyActionText { get; init; } = "";
    public string EmptyActionPage { get; init; } = "";
    public string TableCaption { get; init; } = "";
    public IReadOnlyList<LineChartPoint> Points { get; init; } = [];

    public bool HasData => Points.Any(point => point.A > 0 || point.B > 0);
}

public sealed class LineChartPoint
{
    public string Label { get; init; } = "";
    public double X { get; init; }
    public double YA { get; init; }
    public double YB { get; init; }
    public decimal A { get; init; }
    public decimal B { get; init; }
    public string TooltipTitle { get; init; } = "";
    public string TooltipA { get; init; } = "";
    public string TooltipB { get; init; } = "";
    public string AriaLabel { get; init; } = "";
}

public sealed class ColumnChartModel
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string AxisNote { get; init; } = "";
    public string EmptyMessage { get; init; } = "";
    public string TableCaption { get; init; } = "";
    public IReadOnlyList<ColumnChartItem> Items { get; init; } = [];

    public bool HasData => Items.Any(item => item.Value > 0);
}

public sealed class ColumnChartItem
{
    public string Label { get; init; } = "";
    public string ValueText { get; init; } = "";
    public string Tooltip { get; init; } = "";
    public string AriaLabel { get; init; } = "";
    public decimal Value { get; init; }
    public double Height { get; init; }
    public bool Emphasis { get; init; }
}

public sealed class RankedBarChartModel
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string EmptyMessage { get; init; } = "";
    public string TableCaption { get; init; } = "";
    public IReadOnlyList<RankedBarItem> Items { get; init; } = [];

    public bool HasData => Items.Count > 0;
}

public sealed class RankedBarItem
{
    public string Label { get; init; } = "";
    public string ValueText { get; init; } = "";
    public string Href { get; init; } = "#";
    public string Tooltip { get; init; } = "";
    public string AriaLabel { get; init; } = "";
    public double Width { get; init; }
}

/* ---------- chart arithmetic ---------- */

public static class ChartMath
{
    private static readonly decimal[] NiceSteps = [1m, 1.5m, 2m, 2.5m, 3m, 4m, 5m, 6m, 8m, 10m];

    /// <summary>Rounds an axis maximum up to a readable value (e.g. 726,570 → 800,000).</summary>
    public static decimal NiceMax(decimal max)
    {
        if (max <= 0) return 1m;

        var magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)max)));
        if (magnitude <= 0) magnitude = 1m;

        var normalized = max / magnitude;
        foreach (var step in NiceSteps)
        {
            if (normalized <= step) return step * magnitude;
        }

        return 10m * magnitude;
    }

    /// <summary>Height of a value as a percentage of the axis maximum (0-100).</summary>
    public static double PercentOf(decimal value, decimal max) =>
        max <= 0 ? 0 : Math.Clamp((double)(value / max) * 100d, 0d, 100d);

    /// <summary>SVG-style y coordinate: 0 is the top of the plot.</summary>
    public static double TopPercent(decimal value, decimal max) => 100d - PercentOf(value, max);

    /// <summary>Axis tick labels: ₹4.5L / ₹2.5Cr for rupees, k/M/B for other currencies.</summary>
    public static string Compact(Company company, decimal value) => Compact(CurrencyInfo.From(company), value);

    public static string Compact(CurrencyInfo currency, decimal value)
    {
        var symbol = currency.Symbol;
        var absolute = Math.Abs(value);

        if (string.Equals(currency.Code, "INR", StringComparison.OrdinalIgnoreCase))
        {
            if (absolute >= 10_000_000m) return string.Concat(symbol, Trim(value / 10_000_000m), "Cr");
            if (absolute >= 100_000m) return string.Concat(symbol, Trim(value / 100_000m), "L");
            if (absolute >= 1_000m) return string.Concat(symbol, Trim(value / 1_000m), "k");
            return string.Concat(symbol, Trim(value));
        }

        if (absolute >= 1_000_000_000m) return string.Concat(symbol, Trim(value / 1_000_000_000m), "B");
        if (absolute >= 1_000_000m) return string.Concat(symbol, Trim(value / 1_000_000m), "M");
        if (absolute >= 1_000m) return string.Concat(symbol, Trim(value / 1_000m), "k");
        return string.Concat(symbol, Trim(value));
    }

    public static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Trim(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
