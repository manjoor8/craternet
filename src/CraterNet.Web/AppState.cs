namespace CraterNet.Web;

/// <summary>
/// Holds start-up state so a database failure can be shown in the browser
/// instead of the generic IIS 500 page.
/// </summary>
public sealed class AppState
{
    public string? DatabaseError { get; set; }

    public DateTime LastAttemptUtc { get; set; } = DateTime.MinValue;
}
