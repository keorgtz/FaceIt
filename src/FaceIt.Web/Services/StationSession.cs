using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using FaceIt.Web.Data;

namespace FaceIt.Web.Services;

public sealed record StationSession(int IssuerId, int BusinessId, int IssuerVersion, string Device)
{
    public const string Scheme = "Station";
    public const string Policy = "AttendanceStation";

    public static StationSession Start(Account issuer) => new(issuer.Id, issuer.BusinessId, issuer.SessionVersion,
        Guid.NewGuid().ToString("N"));

    public static StationSession Read(ClaimsPrincipal user) => new(
        int.Parse(user.FindFirstValue("station_issuer")!, CultureInfo.InvariantCulture),
        int.Parse(user.FindFirstValue("station_business")!, CultureInfo.InvariantCulture),
        int.Parse(user.FindFirstValue("station_version")!, CultureInfo.InvariantCulture),
        user.FindFirstValue("station_device")!);

    public ClaimsPrincipal Principal() => new(new ClaimsIdentity(
    [
        new(ClaimTypes.NameIdentifier, Device),
        new("station_issuer", IssuerId.ToString(CultureInfo.InvariantCulture)),
        new("station_business", BusinessId.ToString(CultureInfo.InvariantCulture)),
        new("station_version", IssuerVersion.ToString(CultureInfo.InvariantCulture)),
        new("station_device", Device)
    ], Scheme));
}

public sealed class StationCookieEvents(Accounts accounts) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var station = StationSession.Read(context.Principal!);
        var account = await accounts.SessionMember(station.IssuerId, station.BusinessId, station.IssuerVersion,
            context.HttpContext.RequestAborted);
        if (account?.Role == WebRole.BusinessAdmin)
            return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(StationSession.Scheme);
    }
}
