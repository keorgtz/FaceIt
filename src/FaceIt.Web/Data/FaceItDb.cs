using FaceIt.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Query;

namespace FaceIt.Web.Data;

public enum WebRole { PlatformAdmin = 0, Manager = 1, Employee = 2 }

public abstract class AuditableEntity
{
    public DateTime? CreatedAtUtc { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTime? ModifiedAtUtc { get; set; }
    public int? ModifiedByUserId { get; set; }
}

public sealed class Business : AuditableEntity
{
    public int Id { get; set; }
    public required string Slug { get; set; }
    public required string Name { get; set; }
    public string TimeZoneId { get; set; } = "America/Mexico_City";
    public bool IsActive { get; set; } = true;
    public bool IsPlatform { get; set; }
    public DateOnly? LicensedThrough { get; set; }
    public string? EnrollmentName { get; set; }
    public string? EnrollmentNameKey { get; set; }
    public string? EnrollmentPasswordHash { get; set; }
    public int EnrollmentVersion { get; set; }
    public bool FaceEnabled { get; set; } = true;
    public double FaceThreshold { get; set; } = 0.50;
}

public sealed class Account : AuditableEntity
{
    public int Id { get; set; }
    public int BusinessId { get; set; }
    public Business Business { get; set; } = null!;
    public required string Username { get; set; }
    public required string DisplayName { get; set; }
    public string PasswordHash { get; set; } = "";
    public WebRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public int SessionVersion { get; set; }
    public byte[]? ProtectedFace { get; set; }
}

public sealed class Punch : AuditableEntity
{
    public long Id { get; set; }
    public int BusinessId { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public Guid RequestId { get; set; }
    public PunchKind Kind { get; set; }
    public PunchMethod Method { get; set; }
    public DateTime OccurredUtc { get; set; }
}

public sealed class FaceItDb(DbContextOptions<FaceItDb> options, TimeProvider? clock = null) : DbContext(options)
{
    public DbSet<Business> Businesses => Set<Business>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Punch> Punches => Set<Punch>();
    public int? AuditUserId { get; set; }
    public DateTime AuditNowUtc => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public Task<int> UpdateAuditedAsync<TEntity>(IQueryable<TEntity> query, Action<UpdateSettersBuilder<TEntity>> update,
        CancellationToken ct) where TEntity : AuditableEntity
    {
        var now = AuditNowUtc;
        var userId = AuditUserId;
        return query.ExecuteUpdateAsync(setters =>
        {
            update(setters);
            setters.SetProperty(x => x.ModifiedAtUtc, now).SetProperty(x => x.ModifiedByUserId, userId);
        }, ct);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampAudit();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampAudit();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void StampAudit()
    {
        var now = AuditNowUtc;
        foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = now;
                entry.Entity.CreatedByUserId = AuditUserId;
                entry.Entity.ModifiedAtUtc = null;
                entry.Entity.ModifiedByUserId = null;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(x => x.CreatedAtUtc).IsModified = false;
                entry.Property(x => x.CreatedByUserId).IsModified = false;
                entry.Property(x => x.ModifiedAtUtc).CurrentValue = now;
                entry.Property(x => x.ModifiedAtUtc).IsModified = true;
                entry.Property(x => x.ModifiedByUserId).CurrentValue = AuditUserId;
                entry.Property(x => x.ModifiedByUserId).IsModified = true;
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        var businesses = builder.Entity<Business>();
        businesses.HasIndex(x => x.Slug).IsUnique();
        businesses.HasIndex(x => x.EnrollmentNameKey).IsUnique();
        businesses.Property(x => x.Slug).HasMaxLength(48);
        businesses.Property(x => x.Name).HasMaxLength(100);
        businesses.Property(x => x.TimeZoneId).HasMaxLength(100);
        businesses.Property(x => x.EnrollmentName).HasMaxLength(100);
        businesses.Property(x => x.EnrollmentNameKey).HasMaxLength(200);
        businesses.Property(x => x.EnrollmentPasswordHash).HasMaxLength(512);
        businesses.ToTable(table => table.HasCheckConstraint("CK_Businesses_FaceThreshold", "\"FaceThreshold\" BETWEEN 0.35 AND 0.85"));

        var accounts = builder.Entity<Account>();
        accounts.HasAlternateKey(x => new { x.BusinessId, x.Id });
        accounts.HasIndex(x => new { x.BusinessId, x.Username }).IsUnique();
        accounts.Property(x => x.Username).HasMaxLength(32);
        accounts.Property(x => x.DisplayName).HasMaxLength(100);
        accounts.Property(x => x.PasswordHash).HasMaxLength(512);
        accounts.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);

        var punches = builder.Entity<Punch>();
        punches.HasOne(x => x.Account).WithMany().HasForeignKey(x => new { x.BusinessId, x.AccountId })
            .HasPrincipalKey(x => new { x.BusinessId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        punches.HasIndex(x => new { x.BusinessId, x.AccountId, x.RequestId }).IsUnique();
        punches.HasIndex(x => new { x.BusinessId, x.AccountId, x.Id });
        punches.HasIndex(x => new { x.BusinessId, x.OccurredUtc });
        punches.HasIndex(x => new { x.BusinessId, x.AccountId, x.OccurredUtc, x.Id });
    }
}

public sealed class FaceItDbFactory : IDesignTimeDbContextFactory<FaceItDb>
{
    public FaceItDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<FaceItDb>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__FaceIt") ?? "Host=localhost;Database=faceit").Options);
}
