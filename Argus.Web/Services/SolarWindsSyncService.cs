using Argus.Web.Data;
using Argus.Web.Domain;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data.Common;
namespace Argus.Web.Services;
public sealed class SwisOptions
{
    public string Endpoint { get; set; } = "";
    public string? Username { get; set; }
    public string? PasswordFile { get; set; }
    public bool UseDefaultCredentials { get; set; }
    public bool Enabled { get; set; }
    public string[] ApprovedOrigins { get; set; } = [];
}
public sealed class SwisClient
{
    private readonly HttpClient client;
    private readonly HashSet<string> approvedOrigins = new(StringComparer.OrdinalIgnoreCase);
    public SwisClient(HttpClient client, SwisOptions? hostOptions = null)
    {
        this.client = client;
        foreach (var origin in hostOptions?.ApprovedOrigins ?? [])
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException("Configure exact approved HTTPS origins (scheme, host and port only).");
            approvedOrigins.Add(uri.GetLeftPart(UriPartial.Authority));
        }
        if (!string.IsNullOrWhiteSpace(hostOptions?.Endpoint)) approvedOrigins.Add(ValidateEndpoint(hostOptions.Endpoint).GetLeftPart(UriPartial.Authority));
    }
    public const string Query = "SELECT NodeID, Caption, IPAddress, Status, Vendor, MachineType, LastSync FROM Orion.Nodes";
    public static NodeStatus MapStatus(int raw) => raw switch { 1 => NodeStatus.Up, 2 => NodeStatus.Down, 3 => NodeStatus.Warning, 9 => NodeStatus.Unmanaged, _ => NodeStatus.Unknown };
    public static Uri ValidateEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !uri.AbsolutePath.EndsWith("/Json/Query", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Configure an HTTPS SWIS /Json/Query endpoint without embedded credentials or query parameters.");
        return uri;
    }
    public async Task<IReadOnlyList<SolarWindsNode>> ReadNodesAsync(SwisOptions options, CancellationToken cancellationToken = default)
    {
        var endpoint = ValidateEndpoint(options.Endpoint);
        // Host policy only: per-request/browser settings cannot grant trust.
        if (!approvedOrigins.Contains(endpoint.GetLeftPart(UriPartial.Authority)))
            throw new ArgumentException("SWIS endpoint origin is not approved by host configuration.");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(new { query = Query }) };
        if (!string.IsNullOrWhiteSpace(options.Username))
        {
            if (options.UseDefaultCredentials || string.IsNullOrWhiteSpace(options.PasswordFile)) throw new ArgumentException("Choose one SWIS credential strategy.");
            var password = (await File.ReadAllTextAsync(options.PasswordFile, cancellationToken)).TrimEnd('\r', '\n');
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(options.Username + ":" + password)));
        }
        else if (!options.UseDefaultCredentials && !string.IsNullOrWhiteSpace(options.PasswordFile)) throw new ArgumentException("A SWIS username is required.");
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync<SwisResponse>(cancellationToken: cancellationToken) ?? throw new JsonException("Missing response.");
        if (data.Results is null) throw new JsonException("Missing results.");
        var nodes = data.Results.Select(row =>
        {
            if (row.NodeID <= 0 || string.IsNullOrWhiteSpace(row.Caption) || row.Caption.Length > 256 || string.IsNullOrWhiteSpace(row.IPAddress) || row.IPAddress.Length > 64 || row.Status is null || row.Vendor?.Length > 128 || row.MachineType?.Length > 256)
                throw new JsonException("Invalid inventory record.");
            return new SolarWindsNode(row.NodeID, row.Caption, row.IPAddress, MapStatus(row.Status.Value)) { Vendor = row.Vendor, MachineType = row.MachineType, LastPolledUtc = row.LastSync };
        }).ToArray();
        if (nodes.Select(x => x.SolarWindsNodeId).Distinct().Count() != nodes.Length) throw new JsonException("Duplicate node identifiers.");
        return nodes;
    }
    private sealed record SwisResponse(List<SwisRow>? Results);
    private sealed record SwisRow(int NodeID, string? Caption, string? IPAddress, int? Status, string? Vendor, string? MachineType, DateTimeOffset? LastSync);
}
public sealed class SolarWindsSyncGate
{
    public static SolarWindsSyncGate Shared { get; } = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    public async Task EnterAsync(CancellationToken token)
    {
        if (!await gate.WaitAsync(TimeSpan.FromMinutes(2), token)) throw new TimeoutException("Sync queue wait expired.");
    }
    public void Exit() => gate.Release();
}
public sealed class SolarWindsSyncService(ArgusDbContext db, IArgusRepository repository, SwisClient client, SwisOptions options, SolarWindsSyncGate? syncGate = null)
{
    public async Task<SyncRunEntity> SyncAsync(CancellationToken cancellationToken = default)
    {
        var run = new SyncRunEntity { Status = "Running" };
        var gate = syncGate ?? SolarWindsSyncGate.Shared;
        var entered = false;
        var commitAttempted = false;
        try
        {
            await gate.EnterAsync(cancellationToken); entered = true;
            db.SyncRuns.Add(run); await db.SaveChangesAsync(cancellationToken);
            var storedEndpoint = await db.Settings.Where(x => x.Key == ArgusSettingKeys.SolarWindsEndpoint).Select(x => x.Value).SingleOrDefaultAsync(cancellationToken);
            var effective = new SwisOptions { Endpoint = string.IsNullOrWhiteSpace(options.Endpoint) ? storedEndpoint ?? "" : options.Endpoint, Username = options.Username, PasswordFile = options.PasswordFile, UseDefaultCredentials = options.UseDefaultCredentials };
            var nodes = await client.ReadNodesAsync(effective, cancellationToken);
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
            try
            {
                foreach (var node in nodes) await repository.UpsertSolarWindsNodeAsync(node, cancellationToken);
                run.Status = "Succeeded"; run.ImportedNodeCount = nodes.Count; run.Message = "Inventory and status imported."; run.FinishedUtc = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    commitAttempted = true;
                    await transaction.CommitAsync(cancellationToken);
                    commitAttempted = false;
                }
            }
            catch
            {
                // Cleanup failure must never replace the original provider/commit error.
                if (transaction is not null)
                {
                    try { using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10)); await transaction.RollbackAsync(cleanup.Token); }
                    catch (Exception) { /* best effort; fresh context records terminal outcome */ }
                }
                throw;
            }
        }
        catch (Exception error) when (IsOperationalFailure(error))
        {
            run.Status = commitAttempted ? "OutcomeUnknown" : "Failed";
            run.ImportedNodeCount = 0; run.FinishedUtc = DateTimeOffset.UtcNow;
            run.Message = commitAttempted
                ? "Sync commit outcome is uncertain. Inventory may have changed; reconcile before retrying."
                : "Sync failed. Verify approved endpoint, credentials, certificate trust and database availability; cached inventory remains available.";
            try
            {
                using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await using var fresh = new ArgusDbContext((DbContextOptions<ArgusDbContext>)db.GetService<IDbContextOptions>());
                var persisted = await fresh.SyncRuns.SingleOrDefaultAsync(x => x.Id == run.Id, recovery.Token);
                if (persisted is null) fresh.SyncRuns.Add(run);
                else
                {
                    persisted.Status = run.Status; persisted.Message = run.Message;
                    persisted.ImportedNodeCount = 0; persisted.FinishedUtc = run.FinishedUtc;
                }
                await fresh.SaveChangesAsync(recovery.Token);
            }
            catch (Exception recoveryError) when (IsOperationalFailure(recoveryError))
            { run.Message += " Terminal status could not be persisted; database recovery is required."; }
        }
        finally { if (entered) gate.Exit(); }
        return run;
    }
    private static bool IsOperationalFailure(Exception error) => error is HttpRequestException or JsonException or ArgumentException or IOException or UnauthorizedAccessException or OperationCanceledException or DbUpdateException or DbException or InvalidOperationException or TimeoutException;
}
