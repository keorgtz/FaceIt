using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using FaceIt.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FaceIt.Web.Services;

public class WebRuleException(string message) : Exception(message);

public sealed record SessionAccount(int Id, int BusinessId, string Username, string Name, string BusinessName,
    string BusinessSlug, string TimeZone, WebRole Role, int SessionVersion, string? StationDevice)
{
    public static SessionAccount From(Account account, string? stationDevice = null) => new(account.Id, account.BusinessId, account.Username,
        account.DisplayName, account.Business.Name, account.Business.Slug, account.Business.TimeZoneId, account.Role, account.SessionVersion, stationDevice);

    public static SessionAccount Read(ClaimsPrincipal user) => new(
        int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture),
        int.Parse(user.FindFirstValue("business_id")!, CultureInfo.InvariantCulture), user.FindFirstValue("username")!,
        user.Identity!.Name!, user.FindFirstValue("business_name")!, user.FindFirstValue("business_slug")!,
        user.FindFirstValue("time_zone")!, Enum.Parse<WebRole>(user.FindFirstValue(ClaimTypes.Role)!),
        int.Parse(user.FindFirstValue("session_version")!, CultureInfo.InvariantCulture), user.FindFirstValue("manager_station"));

    public ClaimsPrincipal Principal()
    {
        var identity = new ClaimsIdentity(
        [
            new(ClaimTypes.NameIdentifier, Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, Name), new(ClaimTypes.Role, Role.ToString()), new("username", Username),
            new("business_id", BusinessId.ToString(CultureInfo.InvariantCulture)), new("business_name", BusinessName),
            new("business_slug", BusinessSlug), new("time_zone", TimeZone),
            new("session_version", SessionVersion.ToString(CultureInfo.InvariantCulture))
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        if (StationDevice is not null)
            identity.AddClaim(new Claim("manager_station", StationDevice));
        return new ClaimsPrincipal(identity);
    }
}

public sealed partial class Accounts(FaceItDb db, IPasswordHasher<Account> passwords, TimeProvider clock)
{
    public const string PlatformSlug = "plataforma";
    public const int MinimumPasswordLength = 4;
    public const string AdminPolicy = "Admin";
    public const string ManagePolicy = "ManageBusiness";
    public const string PlatformPolicy = "ManagePlatform";
    private static readonly Account Dummy = new() { Username = "dummy", DisplayName = "dummy" };
    private static readonly string DummyHash = new PasswordHasher<Account>().HashPassword(Dummy, Guid.NewGuid().ToString());

    public async Task<Account?> Authenticate(string business, string username, string password, CancellationToken ct)
    {
        if (business.Length > 48 || username.Length > 32 || password.Length > 128)
            return null;
        var account = await db.Accounts.Include(x => x.Business).SingleOrDefaultAsync(x =>
            x.Business.Slug == business && x.Username == username, ct);
        var result = passwords.VerifyHashedPassword(account ?? Dummy, account?.PasswordHash ?? DummyHash, password);
        if (result == PasswordVerificationResult.Failed || account is not { IsActive: true })
            return null;
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            // A password hash upgrade does not change the user's credentials.
            var oldHash = account.PasswordHash;
            var newHash = passwords.HashPassword(account, password);
            await db.Accounts.Where(x => x.Id == account.Id && x.PasswordHash == oldHash)
                .ExecuteUpdateAsync(change => change.SetProperty(x => x.PasswordHash, newHash), ct);
        }
        return account;
    }

    public bool CanUse(Business business) => business.IsActive && (business.IsPlatform ||
        business.LicensedThrough is { } through && through >= DateOnly.FromDateTime(
            Attendance.Local(clock.GetUtcNow().UtcDateTime, business.TimeZoneId)));

    public async Task<Account?> SessionMember(int id, int businessId, int version, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().Include(x => x.Business).SingleOrDefaultAsync(x =>
            x.Id == id && x.BusinessId == businessId && x.IsActive && x.SessionVersion == version, ct);
        return account is not null && CanUse(account.Business) ? account : null;
    }

    public async Task Bootstrap(IConfiguration config, CancellationToken ct)
    {
        if (await db.Businesses.AnyAsync(x => x.IsPlatform, ct))
            return;
        var password = config["Bootstrap:Password"];
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Configura Bootstrap__Password para crear el administrador inicial.");
        var business = new Business { Slug = PlatformSlug, Name = "KeorSoft", IsPlatform = true, FaceEnabled = false };
        db.Accounts.Add(CreateAccount(business, config["Bootstrap:Username"] ?? "admin", "Administrador Total",
            password, WebRole.PlatformAdmin));
        await db.SaveChangesAsync(ct);
    }

    public Account CreateAccount(Business business, string username, string name, string password, WebRole role)
    {
        var account = new Account { Business = business, Username = NormalizeUsername(username), DisplayName = Name(name), Role = role };
        account.PasswordHash = HashPassword(account, password);
        return account;
    }

    public string HashPassword(Account account, string password)
    {
        ValidatePassword(password);
        return passwords.HashPassword(account, password);
    }

    public static void ValidatePassword(string password)
    {
        if (password.Length < MinimumPasswordLength || password.Length > 128 || string.IsNullOrWhiteSpace(password))
            throw new WebRuleException($"La contraseña debe tener entre {MinimumPasswordLength} y 128 caracteres.");
    }
    public bool Verify(Account account, string password) => password.Length <= 128 &&
        passwords.VerifyHashedPassword(account, account.PasswordHash, password) != PasswordVerificationResult.Failed;

    public static string Normalize(string text) => text.Trim().ToLowerInvariant();

    public static string NormalizeUsername(string text)
    {
        var normalized = Normalize(text);
        if (!UsernamePattern().IsMatch(normalized))
            throw new WebRuleException("Usa entre 2 y 32 caracteres: letras sin acento, números, punto, guion o guion bajo.");
        return normalized;
    }

    public static string BusinessSlug(string text)
    {
        var normalized = Normalize(text);
        if (!SlugPattern().IsMatch(normalized) || normalized == PlatformSlug)
            throw new WebRuleException("Ingresa un código de negocio de 2 a 48 caracteres con letras, números o guiones.");
        return normalized;
    }

    public static string Name(string text)
    {
        var value = text.Trim();
        if (value.Length is < 2 or > 100 || value.Any(char.IsControl))
            throw new WebRuleException("Ingresa un nombre de 2 a 100 caracteres.");
        return value;
    }

    public static string TimeZoneId(string text)
    {
        var value = text.Trim();
        if (value.Length is < 1 or > 100 || !TimeZoneInfo.TryFindSystemTimeZoneById(value, out _))
            throw new WebRuleException("Ingresa una zona horaria válida, por ejemplo America/Mexico_City.");
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(value, out var iana) ? iana : value;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_.-]{1,31}$")]
    private static partial Regex UsernamePattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,47}$")]
    private static partial Regex SlugPattern();
}

public sealed class FaceItCookieEvents(Accounts accounts) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var session = SessionAccount.Read(context.Principal!);
        var account = await accounts.SessionMember(session.Id, session.BusinessId, session.SessionVersion, context.HttpContext.RequestAborted);
        var allowed = account?.Role switch
        {
            WebRole.PlatformAdmin => account.Business.IsPlatform,
            WebRole.Manager => await HasMatchingStation(context.HttpContext, session),
            _ => false
        };
        if (!allowed)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        var fresh = SessionAccount.From(account!, session.StationDevice);
        if (fresh != session)
        {
            context.ReplacePrincipal(fresh.Principal());
        }
    }

    private static async Task<bool> HasMatchingStation(HttpContext context, SessionAccount session)
    {
        var ticket = await context.AuthenticateAsync(StationSession.Scheme);
        if (ticket.Principal is null || session.StationDevice is null)
            return false;
        var station = StationSession.Read(ticket.Principal);
        return station.BusinessId == session.BusinessId && station.Device == session.StationDevice;
    }
}
