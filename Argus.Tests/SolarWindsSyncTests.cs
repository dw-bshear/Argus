using System.Net;
using System.Text;
using Argus.Web.Data;
using Argus.Web.Domain;
using Argus.Web.Services;
using Microsoft.EntityFrameworkCore;
namespace Argus.Tests;
public class SolarWindsSyncTests
{
    [Theory] [InlineData(0, NodeStatus.Unknown)] [InlineData(1, NodeStatus.Up)] [InlineData(2, NodeStatus.Down)] [InlineData(3, NodeStatus.Warning)] [InlineData(9, NodeStatus.Unmanaged)] [InlineData(999, NodeStatus.Unknown)]
    public void Status_mapping(int raw, NodeStatus expected) => Assert.Equal(expected, SwisClient.MapStatus(raw));
    [Fact] public async Task Query_imports_metadata_and_preserves_local_annotations()
    {
        await using var db = Context(); var repo = new EfArgusRepository(db);
        await repo.UpsertSolarWindsNodeAsync(new SolarWindsNode(42,"Old","10.0.0.1",NodeStatus.Up));
        await repo.UpdateNodeAnnotationAsync(42,"Friendly","Keep notes");
        var handler = new ResponseHandler(HttpStatusCode.OK, "{\"results\":[{\"NodeID\":42,\"Caption\":\"New\",\"IPAddress\":\"10.0.0.42\",\"Status\":2,\"Vendor\":\"Cisco\",\"MachineType\":\"Router\",\"LastSync\":\"2026-10-10T12:00:00Z\"}]}");
        var service = new SolarWindsSyncService(db, repo, new SwisClient(new HttpClient(handler), Options()), Options());
        var run = await service.SyncAsync(); Assert.Equal("Succeeded",run.Status); Assert.Equal(1,run.ImportedNodeCount);
        var node=Assert.Single(repo.GetNodes()); Assert.Equal("New",node.Node.Caption); Assert.Equal("Friendly",node.Node.FriendlyName); Assert.Equal("Keep notes",node.Notes); Assert.Equal("Cisco",node.Node.Vendor); Assert.Equal("Router",node.Node.MachineType); Assert.Equal(DateTimeOffset.Parse("2026-10-10T12:00:00Z"),node.Node.LastPolledUtc);
        Assert.Equal(HttpMethod.Post,handler.Method); Assert.EndsWith("/Json/Query",handler.Uri!.AbsolutePath); Assert.Contains("SELECT NodeID",handler.Body); Assert.DoesNotContain("Create",handler.Body);
    }
    [Theory] [InlineData(HttpStatusCode.Unauthorized,"secret upstream error")] [InlineData(HttpStatusCode.OK,"invalid json")] [InlineData(HttpStatusCode.OK,"{\"results\":[{\"NodeID\":2}]}")]
    public async Task Failure_is_sanitized_and_cached_dashboard_survives(HttpStatusCode code,string body)
    {
        await using var db=Context(); var repo=new EfArgusRepository(db);
        await repo.UpsertSolarWindsNodeAsync(new SolarWindsNode(42,"Cached","10.0.0.42",NodeStatus.Up));
        var service=new SolarWindsSyncService(db,repo,new SwisClient(new HttpClient(new ResponseHandler(code,body)),Options()),Options());
        var run=await service.SyncAsync(); Assert.Equal("Failed",run.Status); Assert.DoesNotContain("secret",run.Message); Assert.Equal("Cached",Assert.Single(repo.GetNodes()).Node.Caption); Assert.NotNull(run.FinishedUtc); Assert.NotNull(ArgusDashboard.Build(repo));
    }
    [Fact] public async Task Insecure_non_loopback_endpoint_is_rejected_without_request()
    {
        var handler=new ResponseHandler(HttpStatusCode.OK,"{\"results\":[]}");
        await Assert.ThrowsAsync<ArgumentException>(()=>new SwisClient(new HttpClient(handler)).ReadNodesAsync(new SwisOptions { Endpoint="http://solarwinds.example.com/Json/Query" })); Assert.Null(handler.Method);
    }
    private static SwisOptions Options()=>new(){Endpoint="https://solarwinds.example.com/SolarWinds/InformationService/v3/Json/Query"};
    [Fact] public async Task Unreadable_credential_file_records_safe_failure()
    {
        await using var db = Context();
        var settings = Options(); settings.Username = "read-account"; settings.PasswordFile = Path.GetTempPath();
        var service = new SolarWindsSyncService(db, new EfArgusRepository(db), new SwisClient(new HttpClient(new ResponseHandler(HttpStatusCode.OK, "{\"results\":[]}")), settings), settings);
        var run = await service.SyncAsync();
        Assert.Equal("Failed", run.Status); Assert.DoesNotContain("read-account", run.Message);
    }
    private static ArgusDbContext Context()=>new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    public sealed class ResponseHandler(HttpStatusCode code,string body):HttpMessageHandler
    {
        public HttpMethod? Method; public Uri? Uri; public string? Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        { Method=request.Method; Uri=request.RequestUri; Body=await request.Content!.ReadAsStringAsync(token); return new HttpResponseMessage(code){Content=new StringContent(body,Encoding.UTF8,"application/json")}; }
    }
}
