using System.Data.Common;
using System.Net;
using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
namespace Argus.Tests;

[Collection("SQLLab")]
public class PrecommitBlockerTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Browser_endpoint_is_rejected_before_password_read_or_request(bool defaults)
    {
        var handler = new SolarWindsSyncTests.ResponseHandler(HttpStatusCode.OK,"{\"results\":[]}");
        var options = new SwisOptions { Endpoint="https://unapproved.example/Json/Query", UseDefaultCredentials=defaults,
            Username=defaults ? null : "reader", PasswordFile=defaults ? null : "/not-present/protected-password" };
        // No host allowlist: the missing file must never be consulted.
        var error = await Assert.ThrowsAsync<ArgumentException>(() => new SwisClient(new HttpClient(handler)).ReadNodesAsync(options));
        Assert.Contains("approved", error.Message); Assert.Null(handler.Method);
    }

    [Theory]
    [InlineData("https://approved.example:444/Json/Query")]
    [InlineData("https://approved.example.evil/Json/Query")]
    [InlineData("https://evil.example/Json/Query")]
    public async Task Request_cannot_expand_host_origin_allowlist(string endpoint)
    {
        var handler=new SolarWindsSyncTests.ResponseHandler(HttpStatusCode.OK,"{\"results\":[]}");
        using var http=new HttpClient(handler);
        var client=new SwisClient(http,new SwisOptions { ApprovedOrigins=["https://approved.example"] });
        await Assert.ThrowsAsync<ArgumentException>(()=>client.ReadNodesAsync(new SwisOptions {
            Endpoint=endpoint, ApprovedOrigins=[new Uri(endpoint).GetLeftPart(UriPartial.Authority)],
            Username="reader",PasswordFile="/not-present/protected-password" }));
        Assert.Null(handler.Method);
    }

    [Fact]
    public async Task Cancelled_wait_does_not_send_request_or_release_another_runs_gate()
    {
        var options=new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var firstDb=new ArgusDbContext(options);await using var secondDb=new ArgusDbContext(options);
        var handler=new OrderedHandler();using var http=new HttpClient(handler);
        var settings=new SwisOptions { Endpoint="https://approved.example/Json/Query" };
        var first=new SolarWindsSyncService(firstDb,new EfArgusRepository(firstDb),new SwisClient(http,settings),settings);
        var second=new SolarWindsSyncService(secondDb,new EfArgusRepository(secondDb),new SwisClient(http,settings),settings);
        var task=first.SyncAsync();await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            using var cancellation=new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            var cancelled=await second.SyncAsync(cancellation.Token).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Failed",cancelled.Status);Assert.Equal(1,handler.Requests);
        }
        finally { handler.Release.TrySetResult();await task.WaitAsync(TimeSpan.FromSeconds(5)); }
        Assert.Equal("Succeeded",(await second.SyncAsync()).Status);Assert.Equal(2,handler.Requests);
    }

    [Fact]
    public async Task Separate_scoped_syncs_do_not_fetch_second_snapshot_before_first_import_finishes()
    {
        var options = new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var writeBarrier=new WriteBarrier();
        await using var firstDb = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>(options).AddInterceptors(writeBarrier).Options); await using var secondDb = new ArgusDbContext(options);
        var handler = new OrderedHandler(); using var http = new HttpClient(handler);
        var settings = new SwisOptions { Endpoint="https://approved.example/Json/Query" };
        var first = new SolarWindsSyncService(firstDb,new EfArgusRepository(firstDb),new SwisClient(http,settings),settings);
        var second = new SolarWindsSyncService(secondDb,new EfArgusRepository(secondDb),new SwisClient(http,settings),settings);
        var firstTask = first.SyncAsync(); await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var secondTask = second.SyncAsync();
        try
        {
            await Task.Delay(150); Assert.Equal(1,handler.Requests);
            handler.Release.TrySetResult();await writeBarrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(150);Assert.Equal(1,handler.Requests);
        }
        finally { handler.Release.TrySetResult();writeBarrier.Release.TrySetResult(); await Task.WhenAll(firstTask,secondTask).WaitAsync(TimeSpan.FromSeconds(5)); }
        Assert.Equal(2,handler.Requests);
        Assert.Equal("Snapshot 2", (await secondDb.SolarWindsNodes.AsNoTracking().SingleAsync()).Caption);
    }

    [SqlLabFact]
    public async Task Provider_and_transaction_failures_are_terminal_sanitized_and_do_not_mask_rollback()
    {
        var connection=(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("ARGUS_SQL_TEST_CONFIG")!)).Trim();
        var modes=new[]{"begin","write","dbwrite","commit","dbcommit","rollback","committed","initial"};
        foreach(var mode in modes)
        {
            var fault = new TransactionFault(mode);
            var saveFault = new SaveFault(mode);
            var options = new DbContextOptionsBuilder<ArgusDbContext>().UseSqlServer(connection).AddInterceptors(fault,saveFault).Options;
            await using var db = new ArgusDbContext(options);
            var id=82000+Array.IndexOf(modes,mode);
            var body=$"{{\"results\":[{{\"NodeID\":{id},\"Caption\":\"Probe\",\"IPAddress\":\"10.82.0.1\",\"Status\":1}}]}}";
            using var http=new HttpClient(new SolarWindsSyncTests.ResponseHandler(HttpStatusCode.OK,body));
            var settings=new SwisOptions { Endpoint="https://approved.example/Json/Query" };
            var service=new SolarWindsSyncService(db,new EfArgusRepository(db),new SwisClient(http,settings),settings);
            try
            {
                var run=await service.SyncAsync();
                Assert.Equal(mode is "commit" or "dbcommit" or "committed" ? "OutcomeUnknown" : "Failed",run.Status);
                Assert.DoesNotContain("private-provider",run.Message); Assert.NotNull(run.FinishedUtc);
                await using var verify=new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseSqlServer(connection).Options);
                var persisted=await verify.SyncRuns.SingleAsync(x=>x.Id==run.Id); Assert.Equal(run.Status,persisted.Status);
                Assert.Equal(mode=="committed",await verify.SolarWindsNodes.AnyAsync(x=>x.SolarWindsNodeId==id));
                if(mode=="rollback") Assert.True(fault.RollbackAttempted);
            }
            finally
            {
                await using var cleanup=new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseSqlServer(connection).Options);
                var node=await cleanup.SolarWindsNodes.SingleOrDefaultAsync(x=>x.SolarWindsNodeId==id);
                if(node is not null){cleanup.SolarWindsNodes.Remove(node);await cleanup.SaveChangesAsync();}
            }
        }
    }
    private sealed class OrderedHandler : HttpMessageHandler
    {
        public int Requests; public TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var number=Interlocked.Increment(ref Requests);
            if(number==1){Entered.TrySetResult();await Release.Task.WaitAsync(token);}
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent($"{{\"results\":[{{\"NodeID\":83001,\"Caption\":\"Snapshot {number}\",\"IPAddress\":\"10.83.0.1\",\"Status\":1}}]}}")};
        }
    }
    private sealed class WriteBarrier:SaveChangesInterceptor
    {
        private int calls;
        public TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData data,int result,CancellationToken token=default)
        {
            if(Interlocked.Increment(ref calls)==2){Entered.TrySetResult();await Release.Task.WaitAsync(token);}
            return result;
        }
    }
    private sealed class SaveFault(string mode):SaveChangesInterceptor
    {
        private int calls;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData data,int result,CancellationToken token=default)
        {
            var call=Interlocked.Increment(ref calls);
            if(call==1 && mode=="initial")throw new ProviderFault();
            if(call==2 && mode is "write" or "rollback") throw new InvalidOperationException("private-provider write failure");
            if(call==2 && mode=="dbwrite")throw new ProviderFault();
            return ValueTask.FromResult(result);
        }
    }
    private sealed class TransactionFault(string mode):DbTransactionInterceptor
    {
        public bool RollbackAttempted;
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,TransactionStartingEventData data,InterceptionResult<DbTransaction> result,CancellationToken token=default)
        { if(mode=="begin")throw new InvalidOperationException("private-provider begin failure");return ValueTask.FromResult(result); }
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,TransactionEventData data,InterceptionResult result,CancellationToken token=default)
        { if(mode=="commit")throw new InvalidOperationException("private-provider commit failure");if(mode=="dbcommit")throw new ProviderFault();return ValueTask.FromResult(result); }
        public override Task TransactionCommittedAsync(DbTransaction transaction,TransactionEndEventData data,CancellationToken token=default)
        { if(mode=="committed")throw new InvalidOperationException("private-provider commit acknowledgement failure");return Task.CompletedTask; }
        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(DbTransaction transaction,TransactionEventData data,InterceptionResult result,CancellationToken token=default)
        { RollbackAttempted=true;if(mode=="rollback")throw new InvalidOperationException("private-provider rollback failure");return ValueTask.FromResult(result); }
    }
    private sealed class ProviderFault():DbException("private-provider database failure");
}
