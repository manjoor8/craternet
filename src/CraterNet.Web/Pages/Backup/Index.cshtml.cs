using CraterNet.Web.Data;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Backup;

[RequestSizeLimit(200_000_000)]
[RequestFormLimits(MultipartBodyLengthLimit = 200_000_000)]
public sealed class IndexModel(DatabaseBackupService backup, Db db, ILogger<IndexModel> logger) : PageModel
{
    [BindProperty]
    public IFormFile? Upload { get; set; }

    [BindProperty]
    public string? ServerPath { get; set; }

    [BindProperty]
    public bool ConfirmRestore { get; set; }

    public IReadOnlyList<TableSummary> Tables { get; private set; } = [];
    public string Database { get; private set; } = "";
    public string BackupFolder { get; private set; } = "";
    public string? Flash { get; private set; }
    public string? Snapshot { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Flash = TempData["Flash"] as string;
        Snapshot = TempData["Snapshot"] as string;
        await LoadAsync(cancellationToken);
    }

    public async Task<IActionResult> OnGetExportAsync(CancellationToken cancellationToken)
    {
        var (fileName, content) = await backup.ExportAsync(cancellationToken);

        // Make it an unambiguous browser download: octet-stream, attachment filename, no caching.
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        return new FileContentResult(content, "application/octet-stream")
        {
            FileDownloadName = fileName,
            EnableRangeProcessing = false
        };
    }

    public async Task<IActionResult> OnPostRestoreAsync(CancellationToken cancellationToken)
    {
        string? temporaryFile = null;

        try
        {
            if (!ConfirmRestore)
            {
                Error = "Tick the confirmation box to replace the current data.";
                await LoadAsync(cancellationToken);
                return Page();
            }

            string path;
            if (Upload is { Length: > 0 })
            {
                temporaryFile = Path.Combine(Path.GetTempPath(), $"craternet-restore-{Guid.NewGuid():N}.sql");
                await using (var stream = System.IO.File.Create(temporaryFile))
                {
                    await Upload.CopyToAsync(stream, cancellationToken);
                }

                path = temporaryFile;
            }
            else if (!string.IsNullOrWhiteSpace(ServerPath))
            {
                path = ServerPath.Trim().Trim('"');
            }
            else
            {
                throw new InvalidOperationException("Choose a .sql backup file or enter its full path.");
            }

            var (tables, snapshot) = await backup.RestoreAsync(path, cancellationToken);

            TempData["Flash"] = $"Restored {tables} table(s) from {Path.GetFileName(path)}.";
            TempData["Snapshot"] = snapshot;
            return RedirectToPage("/Backup/Index");
        }
        catch (InvalidOperationException ex)
        {
            Error = ex.Message;
            await LoadAsync(cancellationToken);
            return Page();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Database restore failed");
            Error = ex.Message + (ex.InnerException is null ? "" : " — " + ex.InnerException.Message);
            await LoadAsync(cancellationToken);
            return Page();
        }
        finally
        {
            if (temporaryFile is not null)
            {
                try { System.IO.File.Delete(temporaryFile); } catch { /* best effort */ }
            }
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Tables = await backup.TablesAsync(cancellationToken);
        Database = db.Builder().Database ?? "";
        BackupFolder = backup.BackupFolder;
    }
}
