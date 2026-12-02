using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using FaceIt.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FaceIt.Web.Services;

public sealed class WebRuleException(string message) : Exception(message);

public sealed record SessionAccount(int Id, int BusinessId, string Username, string Name, string BusinessName,
    string BusinessSlug, string TimeZone, WebRole Role, int SessionVersion)
{
    public static SessionAccount From(Account account) => new(account.Id, account.BusinessId, account.Username,
        account.DisplayName, account.Business.Name, account.Business.Slug, account.Business.TimeZoneId, account.Role, account.SessionVersion);

    public static SessionAccount Read(ClaimsPrincipal user) => new(
        int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture),
        int.Parse(user.FindFirstValue("business_id")!, CultureInfo.InvariantCulture), user.FindFirstValue("username")!,
        user.Identity!.Name!, user.FindFirstValue("business_name")!, user.FindFirstValue("business_slug")!,
        user.FindFirstValue("time_zone")!, Enum.Parse<WebRole>(user.FindFirstValue(ClaimTypes.Role)!),
        int.Parse(user.FindFirstValue("session_version")!, CultureInfo.InvariantCulture));

    public ClaimsPrincipal Principal() => new(new ClaimsIdentity(
    [
        new(ClaimTypes.NameIdentifier, Id.ToString(CultureInfo.InvariantCulture)),
        new(ClaimTypes.Name, Name), new(ClaimTypes.Role, Role.ToString()), new("username", Username),
        new("business_id", BusinessId.ToString(CultureInfo.InvariantCulture)), new("business_name", BusinessName),
        new("business_slug", BusinessSlug), new("time_zone", TimeZone),
        new("session_version", SessionVersion.ToString(CultureInfo.InvariantCulture))
    ], CookieAuthenticationDefaults.AuthenticationScheme));
}

public sealed partial class Accounts(FaceItDb db, IPasswordHasher<Account> passwords)
{
    public const string PlatformSlug = "plataforma";
    public const string BusinessPolicy = "Business";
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
        if (result == PasswordVerificationResult.Failed || account is not { IsActive: true, Business.IsActive: true })
            return null;
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            var oldHash = account.PasswordHash;
            var newHash = passwords.HashPassword(account, password);
            await db.Accounts.Where(x => x.Id == account.Id && x.PasswordHash == oldHash)
                .ExecuteUpdateAsync(change => change.SetProperty(x => x.PasswordHash, newHash), ct);
        }
        return account;
    }

    public async Task Bootstrap(IConfiguration config, CancellationToken ct)
    {
        if (await db.Businesses.AnyAsync(x => x.IsPlatform, ct))
            return;
        var password = config["Bootstrap:Password"];
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Configura Bootstrap__Password para crear el administrador inicial.");
        var business = new Business { Slug = PlatformSlug, Name = "KeorSoft", IsPlatform = true, FaceEnabled = false };
        db.Accounts.Add(CreateAccount(business, config["Bootstrap:Username"] ?? "admin", "Administrador de plataforma",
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
        var minimum = account.Role == WebRole.Employee ? 8 : 12;
        if (password.Length < minimum || password.Length > 128 || string.IsNullOrWhiteSpace(password))
            throw new WebRuleException($"La contraseña debe tener entre {minimum} y 128 caracteres.");
        return passwords.HashPassword(account, password);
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

public sealed class FaceItCookieEvents(FaceItDb db) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var session = SessionAccount.Read(context.Principal!);
        var fresh = await db.Accounts.AsNoTracking().Where(x =>
            x.Id == session.Id && x.BusinessId == session.BusinessId && x.IsActive && x.Business.IsActive)
            .Select(x => new SessionAccount(x.Id, x.BusinessId, x.Username, x.DisplayName, x.Business.Name, x.Business.Slug,
                x.Business.TimeZoneId, x.Role, x.SessionVersion)).SingleOrDefaultAsync(context.HttpContext.RequestAborted);
        if (fresh is null || fresh.SessionVersion != session.SessionVersion)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        if (fresh != session)
        {
            context.ReplacePrincipal(fresh.Principal());
            context.ShouldRenew = true;
        }
    }
}
