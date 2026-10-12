namespace Argus.Tests;
public class AuthUpgradeContracts
{
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
    [Fact] public void Upgrade_is_versioned_idempotent_preserves_users_and_has_no_password_seed()
    {
        var sql = File.ReadAllText(Path.Combine(Root, "docs/sql/002-credential-access.sql"));
        Assert.Contains("ArgusSchemaVersions", sql); Assert.Contains("COL_LENGTH", sql); Assert.Contains("NormalizedUsername", sql); Assert.Contains("SecurityStamp", sql); Assert.Contains("BEGIN TRANSACTION", sql);
        Assert.Contains("HAVING COUNT(*) > 1", sql); Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("password1234", sql);
    }
    [Fact] public void Setup_and_package_carry_keyring_and_upgrade_artifact_without_broad_grants()
    {
        var setup = File.ReadAllText(Path.Combine(Root, "tools/Initialize-ArgusDatabase.ps1")); Assert.Contains("KeyRingPath", setup);
        var package = File.ReadAllText(Path.Combine(Root, "tools/package-windows.py")); Assert.Contains("Authentication__KeyRingPath", package);
        var grants = File.ReadAllText(Path.Combine(Root, "docs/sql/002-runtime-grants.sql")); Assert.Contains("INSERT, UPDATE", grants); Assert.Contains("Users", grants); Assert.DoesNotContain("db_owner", grants);
    }
}
