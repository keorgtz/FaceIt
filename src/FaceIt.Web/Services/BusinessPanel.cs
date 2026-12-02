using System.Globalization;
using FaceIt.Web.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace FaceIt.Web.Services;

public static class BusinessPanel
{
    public static int? ResolveId(HttpContext context, SessionAccount actor)
    {
        if (!context.Request.Query.TryGetValue("businessId", out var values))
            return actor.Role == WebRole.Manager ? actor.BusinessId : null;
        if (values.Count != 1 || !int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return null;
        return actor.Role == WebRole.PlatformAdmin || (actor.Role == WebRole.Manager && actor.BusinessId == id) ? id : null;
    }

    public static int? PlatformId(HttpContext context, SessionAccount actor) =>
        actor.Role == WebRole.PlatformAdmin ? ResolveId(context, actor) : null;

    public static Task<Business?> Find(FaceItDb db, HttpContext context, SessionAccount actor) =>
        ResolveId(context, actor) is { } id
            ? db.Businesses.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && !x.IsPlatform, context.RequestAborted)
            : Task.FromResult<Business?>(null);

    public static string UnavailablePage(HttpContext context, SessionAccount actor) =>
        actor.Role == WebRole.PlatformAdmin && !context.Request.Query.ContainsKey("businessId") ? "/negocios" : "/denegado";

    public static string Link(string path, int? platformBusinessId) =>
        platformBusinessId is { } id ? QueryHelpers.AddQueryString(path, "businessId", id.ToString(CultureInfo.InvariantCulture)) : path;
}
