using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
namespace Argus.Tests;
[Collection("SQLLab")]
public class SwisHttpsIntegrationTests
{
    [Fact] public async Task Real_HttpClient_queries_controlled_HTTPS_endpoint_and_records_failures()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder(); names.AddIpAddress(IPAddress.Loopback); names.AddDnsName("localhost"); request.CertificateExtensions.Add(names.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddHours(1));
        // Schannel cannot use the ephemeral private key returned by CreateSelfSigned.
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
        var builder=WebApplication.CreateBuilder(); builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server=>server.Listen(IPAddress.Loopback,0,listen=>listen.UseHttps(certificate)));
        await using var app=builder.Build(); var fail=false; var requests=0;
        app.MapPost("/Json/Query",async (HttpContext context)=>
        {
            requests++; using var json=await JsonDocument.ParseAsync(context.Request.Body);
            Assert.Equal(SwisClient.Query,json.RootElement.GetProperty("query").GetString());
            if(fail) { context.Response.StatusCode=503; await context.Response.WriteAsync("private upstream error"); }
            else await context.Response.WriteAsJsonAsync(new { results=new[]{new { NodeID=81001,Caption="Controlled HTTPS Node",IPAddress="10.81.0.1",Status=1,Vendor="Test",MachineType="Fixture",LastSync="2026-10-10T12:00:00Z" }} });
        });
        await app.StartAsync();
        try
        {
            var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            // Pin only this ephemeral test certificate; production handler never bypasses trust.
            using var http=new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback=(_,cert,_,_)=>cert?.Thumbprint==certificate.Thumbprint,AllowAutoRedirect=false });
            var file=Environment.GetEnvironmentVariable("ARGUS_SQL_TEST_CONFIG");
            var options=new DbContextOptionsBuilder<ArgusDbContext>();
            if(file is null) options.UseInMemoryDatabase(Guid.NewGuid().ToString()); else options.UseSqlServer((await File.ReadAllTextAsync(file)).Trim());
            await using var db=new ArgusDbContext(options.Options); var repo=new EfArgusRepository(db);
            var hostPolicy=new SwisOptions { ApprovedOrigins=[address] };
            var service=new SolarWindsSyncService(db,repo,new SwisClient(http,hostPolicy),new SwisOptions { Endpoint=address+"/Json/Query" });
            var success=await service.SyncAsync(); Assert.Equal("Succeeded",success.Status); Assert.Equal(1,success.ImportedNodeCount);
            fail=true; var failed=await service.SyncAsync(); Assert.Equal("Failed",failed.Status); Assert.DoesNotContain("private",failed.Message);
            Assert.Contains(repo.GetNodes(),node=>node.Node.SolarWindsNodeId==81001 && node.Node.Caption=="Controlled HTTPS Node"); Assert.Equal(2,requests);
            if(file is not null) { db.SolarWindsNodes.Remove(await db.SolarWindsNodes.SingleAsync(x=>x.SolarWindsNodeId==81001)); await db.SaveChangesAsync(); }
        }
        finally { await app.StopAsync(); }
    }
}
