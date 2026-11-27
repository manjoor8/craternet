using System.Net;
using System.Text.RegularExpressions;

namespace CraterNet.Web;

public static class HtmlNotes
{
    /// <summary>
    /// Notes may be rich text (imported from Crater) or plain text typed in this app.
    /// Plain text is encoded; rich text is passed through after stripping scripts and inline handlers.
    /// </summary>
    public static string Render(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return string.Empty;

        if (!notes.Contains('<'))
        {
            return WebUtility.HtmlEncode(notes).Replace("\r\n", "\n").Replace("\n", "<br />");
        }

        var cleaned = Regex.Replace(notes, "<(script|style)[^>]*>.*?</\\1>", string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        cleaned = Regex.Replace(cleaned, "\\son[a-z]+\\s*=\\s*\"[^\"]*\"", string.Empty, RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, "\\son[a-z]+\\s*=\\s*'[^']*'", string.Empty, RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, "javascript:", string.Empty, RegexOptions.IgnoreCase);
        return cleaned;
    }
}
