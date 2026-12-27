using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;

public class DatabaseConnectionSettingsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "argus-sql-settings-" + Guid.NewGuid());
    private const string Original = "Server=sql.example.test;Database=Argus;User ID=argus_runtime;Password=original-fixture-password;Encrypt=True";
    private ArgusDbContext Db(int role = 3)
    {
        var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new() { Id = 1, UserKey = "actor", NormalizedUsername = "ACTOR", RoleId = role });
        db.SaveChanges();
        return db;
    }
    private sealed class Probe(bool success = true) : IDatabaseConnectionProbe
    {
        public int Calls;
        public string? Connection;
        public Task<DatabaseConnectionResult> TestAsync(string connection, CancellationToken ct)
        {
            Calls++; Connection = connection;
            return Task.FromResult(new DatabaseConnectionResult(success, success ? "Connection and Argus runtime checks succeeded." : "SQL connection or readiness checks failed."));
        }
    }
    private string FilePath()
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "sql.txt");
        File.WriteAllText(file, Original);
        return file;
    }
    private static DatabaseConnectionInput Input() => new() { Server = "sql.example.test", Database = "Argus", Username = "argus_runtime", Authentication = "Sql" };

    [Fact]
    public void Reading_unconfigured_sql_only_displays_metadata_without_probing()
    {
        using var db = Db(); var probe = new Probe();
        var runtime = new DatabaseConnectionRuntime(null, null, []);
        var service = new DatabaseConnectionSettingsService(db, runtime, probe);
        var view = service.Read();
        Assert.Empty(view.ActiveServer); Assert.Empty(view.ActiveDatabase);
        Assert.False(view.HasSavedPassword); Assert.False(view.PendingRestart);
        Assert.False(view.CanSave); Assert.Null(runtime.ActiveConnectionString);
        Assert.Equal(0, probe.Calls); Assert.Null(probe.Connection);
    }

    [Fact]
    public void Reading_legacy_sql_encryption_settings_does_not_open_or_rewrite_a_connection()
    {
        using var db = Db(); var probe = new Probe();
        var legacy = Original.Replace("Encrypt=True", "Encrypt=False", StringComparison.Ordinal);
        Assert.NotEqual(Original, legacy);
        var runtime = new DatabaseConnectionRuntime(legacy, null, []);
        var service = new DatabaseConnectionSettingsService(db, runtime, probe);
        var view = service.Read();
        Assert.Equal("sql.example.test", view.ActiveServer); Assert.Equal("Argus", view.ActiveDatabase);
        Assert.True(view.HasSavedPassword); Assert.False(view.PendingRestart);
        Assert.Equal(legacy, runtime.ActiveConnectionString);
        Assert.Equal(0, probe.Calls); Assert.Null(probe.Connection);
        Assert.DoesNotContain(new SqlConnectionStringBuilder(Original).Password,
            System.Text.Json.JsonSerializer.Serialize(view));
    }

    [Theory]
    [InlineData("Sql")]
    [InlineData("Windows")]
    public async Task Probing_legacy_configuration_requires_encryption_without_changing_runtime(string authentication)
    {
        using var db = Db(); var file = FilePath(); var probe = new Probe();
        var legacy = Original.Replace("Encrypt=True", "Encrypt=False", StringComparison.Ordinal);
        Assert.NotEqual(Original, legacy); File.WriteAllText(file, legacy);
        var runtime = new DatabaseConnectionRuntime(legacy, file, []);
        var service = new DatabaseConnectionSettingsService(db, runtime, probe);
        var input = Input(); input.Authentication = authentication;
        Assert.True((await service.TestAsync(1, input, null)).Success);
        Assert.Equal(1, probe.Calls);
        var candidate = new SqlConnectionStringBuilder(probe.Connection);
        Assert.Contains(candidate.Encrypt.ToString(), new[] { "True", "Mandatory" });
        Assert.False(candidate.TrustServerCertificate);
        Assert.Equal(authentication == "Windows", candidate.IntegratedSecurity);
        Assert.Equal(legacy, runtime.ActiveConnectionString); Assert.Equal(legacy, File.ReadAllText(file));
    }

    [Fact]
    public async Task Test_uses_encryption_and_does_not_change_file_or_runtime()
    {
        using var db = Db(); var file = FilePath(); var probe = new Probe();
        var runtime = new DatabaseConnectionRuntime(Original, file, ["sql.example.test"]);
        var service = new DatabaseConnectionSettingsService(db, runtime, probe);
        Assert.True((await service.TestAsync(1, Input(), "candidate-fixture-password")).Success);
        Assert.Equal(Original, File.ReadAllText(file)); Assert.Equal(Original, runtime.ActiveConnectionString);
        Assert.Equal("candidate-fixture-password", new SqlConnectionStringBuilder(probe.Connection).Password);
        Assert.Contains(new SqlConnectionStringBuilder(probe.Connection).Encrypt.ToString(), new[] { "True", "Mandatory" });
    }

    [Fact]
    public async Task Save_is_tested_staged_backed_up_and_does_not_switch_running_connection()
    {
        using var db = Db(); var file = FilePath(); var probe = new Probe();
        var runtime = new DatabaseConnectionRuntime(Original, file, ["sql.example.test"]);
        var service = new DatabaseConnectionSettingsService(db, runtime, probe);
        var input = Input(); input.Database = "ArgusNext";
        Assert.True((await service.SaveAsync(1, input, "new-fixture-password")).Success);
        Assert.Equal(1, probe.Calls);
        Assert.Equal("ArgusNext", new SqlConnectionStringBuilder(File.ReadAllText(file)).InitialCatalog);
        Assert.Equal(Original, runtime.ActiveConnectionString);
        Assert.Contains(Directory.GetFiles(root, "*.previous"), path => File.ReadAllText(path) == Original);
        var view = service.Read();
        Assert.True(view.PendingRestart); Assert.Equal("ArgusNext", view.Form.Database); Assert.Equal("Argus", view.ActiveDatabase);
        Assert.DoesNotContain("new-fixture-password", System.Text.Json.JsonSerializer.Serialize(view));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        var restarted = new DatabaseConnectionSettingsService(db, new DatabaseConnectionRuntime(File.ReadAllText(file), file, ["sql.example.test"]), probe);
        Assert.False(restarted.Read().PendingRestart);
    }

    [Fact]
    public async Task Failed_readiness_check_cannot_replace_the_existing_connection_file()
    {
        using var db = Db(); var file = FilePath();
        var service = new DatabaseConnectionSettingsService(db, new(Original, file, []), new Probe(false));
        Assert.False((await service.SaveAsync(1, Input(), "failed-fixture-password")).Success);
        Assert.Equal(Original, File.ReadAllText(file)); Assert.Empty(Directory.GetFiles(root, "*.previous"));
    }

    [Theory]
    [InlineData(1)] [InlineData(2)]
    public async Task Nonadministrator_cannot_probe_or_write_database_configuration(int role)
    {
        using var db = Db(role); var probe = new Probe(); var file = FilePath();
        var service = new DatabaseConnectionSettingsService(db, new(Original, file, []), probe);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.TestAsync(1, Input(), "secret-fixture-password"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAsync(1, Input(), "secret-fixture-password"));
        Assert.Equal(0, probe.Calls); Assert.Equal(Original, File.ReadAllText(file));
    }

    [Fact]
    public async Task Blank_password_is_reused_only_for_the_same_destination_and_identity()
    {
        using var db = Db(); var probe = new Probe(); var file = FilePath();
        var service = new DatabaseConnectionSettingsService(db, new(Original, file, []), probe);
        Assert.True((await service.TestAsync(1, Input(), null)).Success);
        Assert.Equal("original-fixture-password", new SqlConnectionStringBuilder(probe.Connection).Password);
        var changed = Input(); changed.Database = "Other";
        await Assert.ThrowsAsync<ArgumentException>(() => service.TestAsync(1, changed, null));
        changed.Database = "argus";
        await Assert.ThrowsAsync<ArgumentException>(() => service.TestAsync(1, changed, null));
    }

    [Fact]
    public async Task Unapproved_target_is_rejected_before_probe_or_password_use()
    {
        using var db = Db(); var probe = new Probe(); var input = Input(); input.Server = "unapproved.example.test";
        var service = new DatabaseConnectionSettingsService(db, new(Original, FilePath(), []), probe);
        await Assert.ThrowsAsync<ArgumentException>(() => service.TestAsync(1, input, "fixture-password"));
        Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task Inline_only_configuration_cannot_claim_to_be_saved_for_restart()
    {
        using var db = Db(); var probe = new Probe();
        var service = new DatabaseConnectionSettingsService(db, new(Original, null, []), probe);
        Assert.False(service.Read().CanSave);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(1, Input(), "fixture-password"));
        Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public void Gmsa_is_explicit_in_the_existing_integrated_option_without_a_password_or_account_switch_form()
    {
        var project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        var markup = File.ReadAllText(Path.Combine(project, "Pages/Admin/_DatabaseSettings.cshtml"));
        Assert.Contains("Windows service identity (including gMSA)", markup);
        Assert.Contains("data-windows-sql-help", markup);
        Assert.Contains("Windows manages the password", markup);
        Assert.Contains("does not change the IIS application-pool or Windows service account", markup);
        Assert.Contains("DOMAIN\\ArgusSvc$", markup);
        Assert.DoesNotContain("value=\"Gmsa\"", markup);
        Assert.DoesNotContain("name=\"gmsaPassword\"", markup);
        Assert.DoesNotContain("name=\"gmsaAccount\"", markup);
    }

    [Fact]
    public async Task Gmsa_service_identity_uses_integrated_security_without_saving_posted_or_previous_sql_credentials()
    {
        using var db = Db(); var file = FilePath(); var probe = new Probe();
        var runtime = new DatabaseConnectionRuntime(Original, file, []);
        var service = new DatabaseConnectionSettingsService(db, runtime, probe);
        var input = Input(); input.Authentication = "Windows"; input.Username = @"EXAMPLE\UnrelatedAccount$";
        Assert.True((await service.TestAsync(1, input, "ignored-fixture-password")).Success);
        Assert.Equal(Original, File.ReadAllText(file));
        Assert.True((await service.SaveAsync(1, input, "ignored-fixture-password")).Success);
        var saved = new SqlConnectionStringBuilder(File.ReadAllText(file));
        Assert.True(saved.IntegratedSecurity); Assert.Empty(saved.UserID); Assert.Empty(saved.Password);
        Assert.DoesNotContain("UnrelatedAccount", saved.ConnectionString);
        Assert.DoesNotContain("ignored-fixture-password", saved.ConnectionString);
        Assert.False(saved.TrustServerCertificate);
        Assert.Contains(saved.Encrypt.ToString(), new[] { "True", "Mandatory" });
        Assert.Equal(Original, runtime.ActiveConnectionString);
        var view = service.Read();
        Assert.Equal("Windows", view.Form.Authentication); Assert.Empty(view.Form.Username!);
        Assert.False(view.HasSavedPassword); Assert.True(view.PendingRestart);
    }

    [Fact]
    public async Task Gmsa_mode_still_rejects_unapproved_servers_before_using_the_service_identity()
    {
        using var db = Db(); var probe = new Probe();
        var service = new DatabaseConnectionSettingsService(db, new(Original, FilePath(), []), probe);
        var input = Input(); input.Authentication = "Windows"; input.Server = "unapproved.example.test";
        await Assert.ThrowsAsync<ArgumentException>(() => service.TestAsync(1, input, null));
        Assert.Equal(0, probe.Calls);
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
