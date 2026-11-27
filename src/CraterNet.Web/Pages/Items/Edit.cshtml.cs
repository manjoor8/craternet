using CraterNet.Web.Models;
using CraterNet.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CraterNet.Web.Pages.Items;

public sealed class EditModel(ItemService items) : PageModel
{
    [BindProperty]
    public ItemEditModel Form { get; set; } = new();

    public bool IsNew => Form.Id == 0;

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        if (id is null or 0) return Page();

        var item = await items.GetAsync(id.Value, cancellationToken);
        if (item is null) return NotFound();

        Form = new ItemEditModel
        {
            Id = item.Id,
            Name = item.Name,
            Description = item.Description,
            Unit = item.Unit,
            UnitPrice = item.UnitPrice
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return Page();

        var wasNew = Form.Id == 0;
        await items.SaveAsync(Form, cancellationToken);
        TempData["Flash"] = wasNew ? "Item added." : "Item saved.";
        return RedirectToPage("/Items/Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, CancellationToken cancellationToken)
    {
        await items.DeleteAsync(id, cancellationToken);
        TempData["Flash"] = "Item deleted.";
        return RedirectToPage("/Items/Index");
    }
}
