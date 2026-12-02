using System.Text;
using FaceIt.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FaceIt.Web.Services;

public sealed class BusinessEnrollment(FaceItDb db, IPasswordHasher<Business> passwords)
{
    private const int IdAttempts = 8;
    private static readonly Business Dummy = new() { Name = "", Slug = "" };
    private static readonly string DummyHash = new PasswordHasher<Business>().HashPassword(Dummy, Guid.NewGuid().ToString());

    public static string NewId() => $"ks-{Guid.NewGuid().ToString("N")[^8..]}";

    public static string DisplayId(string id) => id.Length == 11 && id.StartsWith("ks-", StringComparison.Ordinal)
        && id.AsSpan(3).IndexOfAnyExcept("0123456789abcdef") < 0 ? id.ToUpperInvariant() : id;

    public async Task SaveNewBusiness(Business business, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException error) when (error.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_Businesses_Slug"
            })
            {
                if (attempt == IdAttempts)
                    throw new WebRuleException("No se pudo asignar un NegocioId único. Intenta guardar de nuevo.");
                business.Slug = NewId();
            }
        }
    }

    public async Task<Business?> Authenticate(string id, string name, string password, CancellationToken ct)
    {
        if (id.Length is < 2 or > 48 || name.Length is < 2 or > 100 || password.Length is < 1 or > 128)
            return null;

        var business = await db.Businesses.AsNoTracking().SingleOrDefaultAsync(x => !x.IsPlatform && x.Slug == id, ct);
        var hash = business?.EnrollmentPasswordHash;
        var result = passwords.VerifyHashedPassword(business ?? Dummy, hash ?? DummyHash, password);
        return hash is not null && result != PasswordVerificationResult.Failed &&
            business!.EnrollmentNameKey == NameKey(name) ? business : null;
    }

    public void Configure(Business business, string name, string password)
    {
        name = Accounts.Name(name);
        var key = NameKey(name);
        if (key.Length > 200)
            throw new WebRuleException("El nombre único del negocio es demasiado largo.");
        var changePassword = password.Length != 0 || business.EnrollmentPasswordHash is null;
        if (changePassword)
        {
            Accounts.ValidatePassword(password);
            business.EnrollmentPasswordHash = passwords.HashPassword(business, password);
        }
        if (changePassword || key != business.EnrollmentNameKey)
            business.EnrollmentVersion++;
        business.EnrollmentName = name;
        business.EnrollmentNameKey = key;
    }

    private static string NameKey(string name) => name.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
}
