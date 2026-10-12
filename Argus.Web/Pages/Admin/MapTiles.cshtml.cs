using Argus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages.Admin;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
[RequestSizeLimit(PmTilesStore.HardMaximumBytes + 1024 * 1024)]
public class MapTilesModel(IMapTileImportService tileImportService, IWebHostEnvironment environment, PmTilesStore? pmTilesStore = null) : PageModel
{
    private readonly IMapTileImportService _tileImportService = tileImportService;
    private readonly IWebHostEnvironment _environment = environment;

    [BindProperty]
    public IFormFile? TilePackage { get; set; }

    [BindProperty]
    public int MinimumZoom { get; set; } = 3;

    [BindProperty]
    public int MaximumZoom { get; set; } = 8;

    public string TileDestinationPath => Path.Combine(_environment.WebRootPath, "map-tiles");

    public MapTileImportResult? ImportResult { get; private set; }

    [BindProperty] public IFormFile? PmTilesPackage { get; set; }
    public PmTilesArchive? ActiveArchive => pmTilesStore?.Active;
    public long PmTilesUploadLimit => pmTilesStore?.MaximumBytes ?? 0;

    public async Task<IActionResult> OnPostPmTilesAsync(CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        if (PmTilesPackage is null) { ModelState.AddModelError(nameof(PmTilesPackage), "Choose a .pmtiles archive."); return Page(); }
        try
        {
            var result = await pmTilesStore!.ImportAsync(PmTilesPackage, cancellationToken);
            TempData["MapTileImportMessage"] = $"Activated {result.TileType} PMTiles for zoom {result.MinZoom}–{result.MaxZoom}.";
            return RedirectToPage();
        }
        catch (MapTileImportException exception)
        { ModelState.AddModelError(nameof(PmTilesPackage), exception.Message); return Page(); }
    }
    public IActionResult OnPostRasterZip()
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        pmTilesStore!.UseRasterZip();
        TempData["MapTileImportMessage"] = "Using existing raster ZIP map tiles.";
        return RedirectToPage();
    }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        if (TilePackage is null)
        {
            ModelState.AddModelError(nameof(TilePackage), "Choose a map tile .zip package to import.");
        }

        if (MinimumZoom < 0 || MaximumZoom < MinimumZoom || MaximumZoom > 18)
        {
            ModelState.AddModelError(nameof(MaximumZoom), "Choose a valid zoom range between 0 and 18.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        try
        {
            ImportResult = await _tileImportService.ImportAsync(TilePackage!, TileDestinationPath, MinimumZoom, MaximumZoom, cancellationToken);
            TempData["MapTileImportMessage"] = $"Imported {ImportResult.TileCount:N0} offline map tile files for zoom levels {string.Join(", ", ImportResult.ZoomLevels)}.";
            return RedirectToPage();
        }
        catch (MapTileImportException exception)
        {
            ModelState.AddModelError(nameof(TilePackage), exception.Message);
            return Page();
        }
    }
}
