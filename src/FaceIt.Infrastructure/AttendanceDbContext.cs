using FaceIt.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FaceIt.Infrastructure;

internal sealed class AttendanceDbContext(DbContextOptions<AttendanceDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<AttendanceRecord> Attendance => Set<AttendanceRecord>();
    public DbSet<StationSettings> Settings => Set<StationSettings>();

    internal static DbContextOptions<AttendanceDbContext> ForFile(string path) =>
        new DbContextOptionsBuilder<AttendanceDbContext>().UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            DefaultTimeout = 15
        }.ToString()).Options;

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(user =>
        {
            user.Property(x => x.Username).HasMaxLength(32);
            user.Property(x => x.DisplayName).HasMaxLength(80);
            user.HasIndex(x => x.Username).IsUnique();
        });

        model.Entity<AttendanceRecord>(punch =>
        {
            punch.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            punch.HasIndex(x => new { x.UserId, x.Id });
            punch.Property(x => x.OccurredUtc).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        });

        model.Entity<StationSettings>(settings =>
        {
            settings.Property(x => x.Id).ValueGeneratedNever();
            settings.Property(x => x.StationName).HasMaxLength(60);
            settings.Property(x => x.CameraDeviceId).HasMaxLength(4096);
            settings.Property(x => x.CameraDeviceName).HasMaxLength(256);
            settings.HasData(new StationSettings());
        });
    }
}

internal sealed class AttendanceDbContextFactory : IDesignTimeDbContextFactory<AttendanceDbContext>
{
    public AttendanceDbContext CreateDbContext(string[] args) =>
        new(AttendanceDbContext.ForFile(Path.Combine(Path.GetTempPath(), "faceit-design.db")));
}
