using Argus.Web.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Text;

namespace Argus.Web.Services;

public sealed class DatabaseConnectionInput
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public string Authentication { get; set; } = "Sql";
    public string? Username { get; set; }
    public bool TrustServerCertificate { get; set; }
}

public sealed class DatabaseConnectionView
{
    public DatabaseConnectionInput Form { get; set; } = new();
    public string ActiveServer { get; set; } = "";
    public string ActiveDatabase { get; set; } = "";
    public bool CanSave { get; set; }
    public bool PendingRestart { get; set; }
    public bool HasSavedPassword { get; set; }
    public string? Warning { get; set; }
    public string[] ApprovedServers { get; set; } = [];
}

// Secret-bearing runtime state is deliberately not a record (no generated ToString).
public sealed class DatabaseConnectionRuntime(string? activeConnectionString, string? connectionFile, string[] approvedServers)
{
    public string? ActiveConnectionString { get; } = activeConnectionString;
    public string? ConnectionFile { get; } = connectionFile;
    public string[] ApprovedServers { get; } = approvedServers
        .Append(string.IsNullOrWhiteSpace(activeConnectionString) ? "" : new SqlConnectionStringBuilder(activeConnectionString).DataSource)
        .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    public SemaphoreSlim Gate { get; } = new(1, 1);
}

public sealed record DatabaseConnectionResult(bool Success, string Message);
public interface IDatabaseConnectionProbe
{
    Task<DatabaseConnectionResult> TestAsync(string connectionString, CancellationToken ct);
}

public sealed class DatabaseConnectionSettingsService(ArgusDbContext db, DatabaseConnectionRuntime runtime, IDatabaseConnectionProbe probe)
{
    private async Task DemandAsync(int actor, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == actor && x.RoleId == 3 && x.IsActive && !x.DirectoryDisabled && (x.Source == "Local" || x.Source == "Windows"), ct))
            throw new UnauthorizedAccessException();
    }

    public DatabaseConnectionView Read()
    {
        var active = new SqlConnectionStringBuilder(runtime.ActiveConnectionString ?? "");
        var selected = active;
        string? warning = null;
        try
        {
            if (runtime.ConnectionFile is { } file && File.Exists(file)) selected = new SqlConnectionStringBuilder(File.ReadAllText(file).Trim());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            warning = "Saved SQL configuration could not be read. Check the server-managed connection file.";
        }
        return new()
        {
            Form = new() { Server = selected.DataSource, Database = selected.InitialCatalog, Authentication = selected.IntegratedSecurity ? "Windows" : "Sql", Username = selected.IntegratedSecurity ? "" : selected.UserID, TrustServerCertificate = selected.TrustServerCertificate },
            ActiveServer = active.DataSource, ActiveDatabase = active.InitialCatalog,
            CanSave = runtime.ConnectionFile is not null, PendingRestart = !selected.EquivalentTo(active),
            HasSavedPassword = !selected.IntegratedSecurity && selected.Password.Length > 0,
            Warning = warning, ApprovedServers = runtime.ApprovedServers
        };
    }

    public async Task<DatabaseConnectionResult> TestAsync(int actor, DatabaseConnectionInput input, string? password, CancellationToken ct = default)
    {
        await DemandAsync(actor, ct);
        return await probe.TestAsync(Build(input, password), ct);
    }

    public async Task<DatabaseConnectionResult> SaveAsync(int actor, DatabaseConnectionInput input, string? password, CancellationToken ct = default)
    {
        await DemandAsync(actor, ct);
        if (runtime.ConnectionFile is not { } file) throw new ArgumentException("Saving requires an external, non-symlink ConnectionStrings:DefaultConnectionFile configured by the server administrator.");
        if (!await runtime.Gate.WaitAsync(TimeSpan.FromSeconds(30), ct)) return new(false, "SQL configuration is busy. Try again.");
        try
        {
            await DemandAsync(actor, ct);
            if (new FileInfo(file).LinkTarget is not null) throw new ArgumentException("SQL configuration file links cannot be overwritten from Settings.");
            var before = File.Exists(file) ? await File.ReadAllTextAsync(file, ct) : null;
            var connection = Build(input, password);
            var result = await probe.TestAsync(connection, ct);
            if (!result.Success) return result;
            var current = File.Exists(file) ? await File.ReadAllTextAsync(file, ct) : null;
            if (current != before) return new(false, "SQL settings changed on the server. Reload before saving.");
            var directory = Path.GetDirectoryName(file)!;
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
            else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var backup = file + "." + Guid.NewGuid().ToString("N") + ".previous";
            var temporary = file + "." + Guid.NewGuid().ToString("N") + ".new";
            try
            {
                if (before is not null && !OperatingSystem.IsWindows()) await WritePrivateAsync(backup, before, ct);
                await WritePrivateAsync(temporary, connection, ct);
                ct.ThrowIfCancellationRequested();
                if (OperatingSystem.IsWindows() && before is not null)
                    File.Replace(temporary, file, backup, ignoreMetadataErrors: false);
                else File.Move(temporary, file, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException("SQL configuration-file permissions or replacement failed. Check the protected server directory.");
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Never mask the original file failure. */ }
            }
            return new(true, "SQL configuration saved for the next application restart. The running connection is unchanged; no data was copied or migrated.");
        }
        finally { runtime.Gate.Release(); }
    }

    private string Build(DatabaseConnectionInput input, string? password)
    {
        var server = input.Server?.Trim() ?? "";
        var database = input.Database?.Trim() ?? "";
        var username = input.Username?.Trim() ?? "";
        if (server.Length is < 1 or > 256 || database.Length is < 1 or > 128 || server.Any(char.IsControl) || database.Any(char.IsControl)
            || input.Authentication is not ("Sql" or "Windows") || password?.Length > 1024)
            throw new ArgumentException("Enter a valid SQL server, database and authentication method; password maximum is 1024 characters.");
        if (!runtime.ApprovedServers.Contains(server, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("This SQL server is not host-approved. Add its exact name to Database:ApprovedServers on the server before testing.");
        var integrated = input.Authentication == "Windows";
        if (!integrated && (username.Length is < 1 or > 128 || username.Any(char.IsControl))) throw new ArgumentException("Enter the SQL runtime username.");
        var candidate = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = integrated,
            TrustServerCertificate = input.TrustServerCertificate, ConnectTimeout = 8,
            PersistSecurityInfo = false, ApplicationName = "Argus", MultipleActiveResultSets = false
        };
        candidate["Encrypt"] = true;
        if (!integrated)
        {
            candidate.UserID = username;
            if (string.IsNullOrEmpty(password))
            {
                var sources = new List<string?>();
                if (runtime.ConnectionFile is { } file && File.Exists(file)) sources.Add(File.ReadAllText(file).Trim());
                sources.Add(runtime.ActiveConnectionString);
                foreach (var source in sources.Where(x => !string.IsNullOrWhiteSpace(x)))
                {
                    SqlConnectionStringBuilder saved;
                    try { saved = new SqlConnectionStringBuilder(source); }
                    catch (ArgumentException) { throw new ArgumentException("Saved SQL credentials could not be read. Re-enter the password or check the protected connection file."); }
                    if (!saved.IntegratedSecurity && string.Equals(saved.DataSource, server, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(saved.InitialCatalog, database, StringComparison.Ordinal)
                        && saved.UserID == username && saved.Password.Length > 0) { password = saved.Password; break; }
                }
            }
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Enter the SQL password. Re-enter it when changing the server, database or username.");
            candidate.Password = password;
        }
        return candidate.ConnectionString;
    }

    private static async Task WritePrivateAsync(string path, string content, CancellationToken ct)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using var stream = new FileStream(path, options);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        await writer.WriteAsync(content.AsMemory(), ct);
        await writer.FlushAsync(ct);
        stream.Flush(flushToDisk: true);
    }
}
