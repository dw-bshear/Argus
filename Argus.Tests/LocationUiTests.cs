namespace Argus.Tests;
public class LocationUiTests
{
    [Fact] public void Manager_forms_and_explicit_handler_guard_exist()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web/Pages"));
        var markup = File.ReadAllText(Path.Combine(root, "Inventory/_Locations.cshtml"))
            + File.ReadAllText(Path.Combine(root, "Inventory/_Nodes.cshtml"));
        var source = File.ReadAllText(Path.Combine(root, "Locations.cshtml.cs"));
        foreach (var handler in new[] { "SaveLocation", "Assign", "Annotate" }) Assert.Contains($"asp-page-handler=\"{handler}\"", markup);
        Assert.Contains("Unassigned nodes", markup); Assert.Contains("Forbid()", source); Assert.Contains("CanManage", source);
    }
}
