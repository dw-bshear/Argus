using Argus.Web.Data;
using Argus.Web.Pages;
using Argus.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;

public class DashboardSyncTimestampTests
{
    private static ArgusDbContext Db() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static IndexModel Dashboard(ArgusDbContext db)
    {
        var page = new IndexModel(new EfArgusRepository(db), db)
        {
            PageContext = new Microsoft.AspNetCore.Mvc.RazorPages.PageContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role,"View") }, "fixture")) },
                ViewData = new Microsoft.AspNetCore.Mvc.ViewFeatures.ViewDataDictionary(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(), new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary())
            }
        };
        page.OnGet();
        return page;
    }

    [Theory]
    [InlineData("Failed")]
    [InlineData("Running")]
    [InlineData("OutcomeUnknown")]
    public async Task Unsuccessful_attempt_does_not_replace_last_successful_completion(string status)
    {
        using var db = Db();
        var completed = DateTimeOffset.Parse("2026-12-17T04:33:38Z");
        db.SyncRuns.Add(new SyncRunEntity { Status = "Succeeded", FinishedUtc = completed });
        db.SyncRuns.Add(new SyncRunEntity { Status = status, FinishedUtc = completed.AddMinutes(5), Message = "Private failure detail" });
        await db.SaveChangesAsync();

        Assert.Equal(completed, Dashboard(db).LastSuccessfulSyncUtc);
        Assert.Equal(2, await db.SyncRuns.CountAsync());
        Assert.Contains(await db.SyncRuns.ToArrayAsync(), x => x.Status == status);
    }

    [Fact]
    public async Task Latest_successful_completion_wins_even_if_run_ids_have_different_order()
    {
        using var db = Db();
        var first = DateTimeOffset.Parse("2026-12-17T04:33:38Z");
        db.SyncRuns.Add(new SyncRunEntity { Status = "Succeeded", FinishedUtc = first.AddMinutes(2) });
        db.SyncRuns.Add(new SyncRunEntity { Status = "Succeeded", FinishedUtc = first });
        db.SyncRuns.Add(new SyncRunEntity { Status = "Succeeded", FinishedUtc = null });
        await db.SaveChangesAsync();
        Assert.Equal(first.AddMinutes(2), Dashboard(db).LastSuccessfulSyncUtc);

        db.SyncRuns.Add(new SyncRunEntity { Status = "Succeeded", FinishedUtc = first.AddMinutes(10) });
        await db.SaveChangesAsync();
        Assert.Equal(first.AddMinutes(10), Dashboard(db).LastSuccessfulSyncUtc);
    }

    [Fact]
    public async Task No_completed_success_has_no_timestamp_including_when_only_failures_exist()
    {
        using var db = Db();
        Assert.Null(Dashboard(db).LastSuccessfulSyncUtc);
        db.SyncRuns.Add(new SyncRunEntity { Status = "Failed", FinishedUtc = DateTimeOffset.Parse("2026-12-17T04:33:38Z") });
        db.SyncRuns.Add(new SyncRunEntity { Status = "Succeeded" });
        await db.SaveChangesAsync();
        Assert.Null(Dashboard(db).LastSuccessfulSyncUtc);
    }
}
