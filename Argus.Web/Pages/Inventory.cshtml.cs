using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace Argus.Web.Pages;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class InventoryModel(IArgusRepository repository, ArgusDbContext db, LocationManagementService management)
    : LocationsModel(repository, db, management)
{
    public override IActionResult OnGet(string? tab = null)
    {
        if (!CanManage) return Forbid();
        LoadInventory(tab);
        return Page();
    }
}
