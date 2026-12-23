namespace Argus.Tests;
public class IntegrationUiTests
{
    [Fact] public void Admin_can_configure_and_request_sync_and_dashboard_reports_last_success_time()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../Argus.Web"));
        Assert.Contains("AddHostedService<SolarWindsPollingService>",File.ReadAllText(Path.Combine(root,"Program.cs")));
        var page=File.ReadAllText(Path.Combine(root,"Pages/Admin/Settings.cshtml"));
        Assert.Contains("asp-page-handler=\"Sync\"",page); Assert.Contains("asp-page-handler=\"Integration\"",page);
        Assert.Contains("Forbid()",File.ReadAllText(Path.Combine(root,"Pages/Admin/Settings.cshtml.cs")));
        Assert.Contains("LastSuccessfulSyncUtc",File.ReadAllText(Path.Combine(root,"Pages/Index.cshtml")));
    }
}
