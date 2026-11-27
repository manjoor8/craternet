using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages;

public sealed class ErrorModel : PageModel
{
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    public string? RequestId { get; private set; }

    public void OnGet()
    {
        RequestId = HttpContext.TraceIdentifier;
    }
}
