using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Argus.Web.Pages;

public class InventoryModel(IArgusRepository repository, ArgusDbContext db, LocationManagementService management)
    : LocationsModel(repository, db, management)
{
    public override IActionResult OnGet(string? tab = null)
    {
        LoadInventory(tab);
        return Page();
    }
}
