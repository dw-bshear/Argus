namespace Argus.Tests;
public class CredentialHostContracts
{
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
    [Fact] public void Cookie_host_is_environment_independent_with_revalidation_rate_limit_and_persistent_keys()
    {
        var code = File.ReadAllText(Path.Combine(Root, "Argus.Web/Program.cs"));
        Assert.Contains("OnValidatePrincipal", code); Assert.Contains("RejectPrincipal", code); Assert.Contains("UseRateLimiter", code); Assert.Contains("PersistKeysToFileSystem", code);
        Assert.Contains("BootstrapAsync", code); Assert.DoesNotContain("AddAuthentication(IISDefaults", code);
    }
    [Fact] public void User_management_is_a_settings_section_with_search_and_all_three_roles()
    {
        var code = File.ReadAllText(Path.Combine(Root, "Argus.Web/Pages/Admin/Settings.cshtml"));
        Assert.Contains("User Management", code); Assert.Contains("_UserManagement", code); Assert.DoesNotContain("_DirectorySettings", code);
        var users = File.ReadAllText(Path.Combine(Root, "Argus.Web/Pages/Admin/_UserManagement.cshtml"));
        Assert.Contains("user-search", users); Assert.Contains("<table", users); Assert.Contains("Source", users); Assert.Contains("ResetPassword", users);
    }
    [Fact] public void Settings_validation_selects_the_handler_panel_and_preserves_directory_save_fragment()
    {
        var shell = File.ReadAllText(Path.Combine(Root, "Argus.Web/Pages/Admin/Settings.cshtml"));
        Assert.Contains("data-settings-initial-panel", shell); Assert.Contains("data-settings-force-panel", shell);
        var script = File.ReadAllText(Path.Combine(Root, "Argus.Web/wwwroot/js/settings-access.js")); Assert.Contains("settingsForcePanel", script);
        var model = File.ReadAllText(Path.Combine(Root, "Argus.Web/Pages/Admin/Settings.cshtml.cs")); Assert.Contains("ActiveSection", model);
    }
    [Fact] public void Password_change_has_three_write_only_password_inputs()
    {
        var code = File.ReadAllText(Path.Combine(Root, "Argus.Web/Pages/Account/Password.cshtml"));
        Assert.Contains("CurrentPassword", code); Assert.Contains("NewPassword", code); Assert.Contains("ConfirmPassword", code); Assert.DoesNotContain("value=", code);
    }
}
