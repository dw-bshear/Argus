namespace Argus.Web.Services;

public sealed record ViewSelection(MonitoringView Selected, IReadOnlyList<MonitoringView> Available)
{
    public static void Reset(HttpContext context)
    {
        var options = new CookieOptions { Path = context.Request.PathBase.HasValue ? context.Request.PathBase.Value : "/" };
        foreach (var kind in new[] { "Dashboard", "Map" })
            context.Response.Cookies.Delete("Argus.Selected." + kind, options);
    }

    public static MonitoringView Select(HttpContext context, MonitoringViewService service, string kind, string? explicitId)
    {
        var member=MonitoringViewService.Membership(context);
        var id=explicitId;
        if(id is null && context.Request.Cookies.TryGetValue("Argus.Selected."+kind,out var remembered)
            && service.Visible(context.User,kind,member).Any(x=>x.Id==remembered)) id=remembered;
        var view=service.Resolve(context.User,kind,id,member);
        context.Response.Cookies.Append("Argus.Selected."+kind,view.Id,new CookieOptions { HttpOnly=true, Secure=context.Request.IsHttps, SameSite=SameSiteMode.Lax, Path=context.Request.PathBase.HasValue?context.Request.PathBase.Value:"/", IsEssential=true });
        return view;
    }
}
