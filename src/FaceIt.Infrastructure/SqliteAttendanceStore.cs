using System.Security.Cryptography;
using FaceIt.Application;
using FaceIt.Domain;
using Microsoft.EntityFrameworkCore;

namespace FaceIt.Infrastructure;

public sealed class SqliteAttendanceStore(string path) : IAttendanceStore
{
    private readonly DbContextOptions<AttendanceDbContext> _options = AttendanceDbContext.ForFile(path);

    public void Migrate()
    {
        using var db = new AttendanceDbContext(_options);
        db.Database.Migrate();
    }

    public bool HasAdministrator()
    {
        using var db = new AttendanceDbContext(_options);
        return db.Users.Any(user => user.Role == UserRole.Administrator && user.IsActive);
    }

    public User? FindUser(string username)
    {
        using var db = new AttendanceDbContext(_options);
        return db.Users.AsNoTracking().SingleOrDefault(user => user.Username == username);
    }

    public User? FindUser(int id)
    {
        using var db = new AttendanceDbContext(_options);
        return db.Users.AsNoTracking().SingleOrDefault(user => user.Id == id);
    }

    public void CreateFirstAdministrator(User user)
    {
        using var db = new AttendanceDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        if (db.Users.Any(existing => existing.Role == UserRole.Administrator && existing.IsActive))
            throw new AttendanceException("Ya existe un administrador en esta estación.");
        if (db.Users.Any(existing => existing.Username == user.Username))
            throw new AttendanceException("Ese nombre de usuario ya está en uso.");

        db.Users.Add(user);
        db.SaveChanges();
        transaction.Commit();
    }

    public IReadOnlyList<UserSummary> ListUsers()
    {
        using var db = new AttendanceDbContext(_options);
        return db.Users.OrderBy(user => user.DisplayName).ThenBy(user => user.Id)
            .Select(user => new UserSummary(user.Id, user.Username, user.DisplayName, user.Role, user.IsActive,
                user.ProtectedFace != null)).ToList();
    }

    public UserSummary SaveUser(SaveUser request, string? passwordHash)
    {
        using var db = new AttendanceDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        if (db.Users.Any(user => user.Username == request.Username && user.Id != request.Id))
            throw new AttendanceException("Ese nombre de usuario ya está en uso.");

        var person = request.Id is int id
            ? db.Users.Find(id) ?? throw new AttendanceException("El usuario ya no está disponible.")
            : new User { Username = request.Username, DisplayName = request.DisplayName, PasswordHash = passwordHash! };

        if (person is { Role: UserRole.Administrator, IsActive: true } &&
            (request.Role != UserRole.Administrator || !request.IsActive) &&
            !db.Users.Any(user => user.Id != person.Id && user.Role == UserRole.Administrator && user.IsActive))
            throw new AttendanceException("La estación necesita al menos un administrador activo.");

        person.Username = request.Username;
        person.DisplayName = request.DisplayName;
        person.Role = request.Role;
        person.IsActive = request.IsActive;
        if (passwordHash is not null)
            person.PasswordHash = passwordHash;
        if (request.Id is null)
            db.Users.Add(person);
        db.SaveChanges();
        transaction.Commit();
        return new UserSummary(person.Id, person.Username, person.DisplayName, person.Role, person.IsActive,
            person.ProtectedFace is not null);
    }

    public void SaveFace(int id, byte[]? protectedFace)
    {
        using var db = new AttendanceDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        var user = db.Users.Find(id) ?? throw new AttendanceException("El usuario ya no está disponible.");
        if (protectedFace is not null && (!user.IsActive || !db.Settings.Single().FaceEnabled))
            throw new AttendanceException("El registro facial ya no está disponible para este usuario.");
        user.ProtectedFace = protectedFace;
        db.SaveChanges();
        transaction.Commit();
    }

    public IReadOnlyList<FaceCandidate> ListFaceCandidates()
    {
        using var db = new AttendanceDbContext(_options);
        return db.Users.Where(user => user.IsActive && user.ProtectedFace != null)
            .Select(user => new FaceCandidate(user.Id, user.ProtectedFace!)).ToList();
    }

    public AttendanceItem AddPunch(int userId, PunchKind kind, PunchMethod method, DateTime occurredUtc,
        byte[]? expectedFace = null)
    {
        using var db = new AttendanceDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        var user = db.Users.Find(userId);
        if (user is not { IsActive: true })
            throw new AttendanceException("El usuario ya no está activo.");
        if (method == PunchMethod.Face && (expectedFace is null || user.ProtectedFace is null ||
            !CryptographicOperations.FixedTimeEquals(expectedFace, user.ProtectedFace) || !db.Settings.Single().FaceEnabled))
            throw new AttendanceException("El registro facial cambió. Vuelve a intentarlo.");

        var previous = db.Attendance.Where(punch => punch.UserId == userId).OrderByDescending(punch => punch.Id)
            .Select(punch => (PunchKind?)punch.Kind).FirstOrDefault();

        if (!AttendanceRecord.CanFollow(kind, previous))
            throw new AttendanceException(kind == PunchKind.Entry
                ? "Ya tienes una entrada abierta. Marca la salida para cerrarla."
                : "No tienes una entrada abierta. Marca la entrada primero.");

        var punch = new AttendanceRecord { UserId = userId, Kind = kind, Method = method, OccurredUtc = occurredUtc };
        db.Attendance.Add(punch);
        db.SaveChanges();
        transaction.Commit();
        return new AttendanceItem(punch.Id, userId, user.DisplayName, kind, method, occurredUtc);
    }

    public IReadOnlyList<AttendanceItem> ListRecentPunches()
    {
        using var db = new AttendanceDbContext(_options);
        return db.Attendance.Join(db.Users, punch => punch.UserId, user => user.Id, (punch, user) => new { punch, user })
            .OrderByDescending(row => row.punch.Id).Take(250)
            .Select(row => new AttendanceItem(row.punch.Id, row.user.Id, row.user.DisplayName, row.punch.Kind,
                row.punch.Method, row.punch.OccurredUtc)).ToList();
    }

    public IReadOnlyList<AttendanceReportEntry> ListAttendance(DateTime? fromUtc, DateTime? beforeUtc, int? userId,
        PunchKind? kind)
    {
        using var db = new AttendanceDbContext(_options);
        var punches = db.Attendance.AsNoTracking();
        if (fromUtc is { } from)
            punches = punches.Where(punch => punch.OccurredUtc >= from);
        if (beforeUtc is { } before)
            punches = punches.Where(punch => punch.OccurredUtc < before);
        if (userId is { } id)
            punches = punches.Where(punch => punch.UserId == id);
        if (kind is { } movement)
            punches = punches.Where(punch => punch.Kind == movement);

        return (from punch in punches
                join user in db.Users on punch.UserId equals user.Id
                orderby punch.OccurredUtc descending, punch.Id descending
                select new AttendanceReportEntry(punch.Id, user.Id, user.DisplayName, user.Username, punch.Kind,
                    punch.Method, punch.OccurredUtc)).ToList();
    }

    public StationOptions GetOptions()
    {
        using var db = new AttendanceDbContext(_options);
        return StationOptions.From(db.Settings.Single());
    }

    public IReadOnlyList<TimelinePunch> ListTimelinePunches(int? userId, DateTime fromUtc, DateTime beforeUtc)
    {
        using var db = new AttendanceDbContext(_options);
        var punches = db.Attendance.AsNoTracking();
        var users = db.Users.AsNoTracking();
        if (userId is { } selected)
        {
            users = users.Where(user => user.Id == selected);
            punches = punches.Where(punch => punch.UserId == selected);
        }

        // El registro anterior y el siguiente de cada persona completan los turnos que cruzan el periodo.
        var previous = users.Select(user => punches.Where(punch => punch.UserId == user.Id && punch.OccurredUtc < fromUtc)
            .OrderByDescending(punch => punch.OccurredUtc).ThenByDescending(punch => punch.Id)
            .Select(punch => (int?)punch.Id).FirstOrDefault());
        var next = users.Select(user => punches.Where(punch => punch.UserId == user.Id && punch.OccurredUtc >= beforeUtc)
            .OrderBy(punch => punch.OccurredUtc).ThenBy(punch => punch.Id)
            .Select(punch => (int?)punch.Id).FirstOrDefault());
        return punches.Where(punch => (punch.OccurredUtc >= fromUtc && punch.OccurredUtc < beforeUtc) ||
                                      previous.Contains(punch.Id) || next.Contains(punch.Id))
            .OrderBy(punch => punch.OccurredUtc).ThenBy(punch => punch.Id)
            .Select(punch => new TimelinePunch(punch.UserId, punch.Kind, punch.OccurredUtc)).ToList();
    }

    public void SaveOptions(StationOptions options)
    {
        using var db = new AttendanceDbContext(_options);
        var settings = db.Settings.Single();
        settings.StationName = options.StationName;
        settings.FaceEnabled = options.FaceEnabled;
        settings.CameraIndex = options.CameraIndex;
        settings.CameraDeviceId = options.CameraDeviceId;
        settings.CameraDeviceName = options.CameraDeviceName;
        settings.MinimumSimilarity = options.MinimumSimilarity;
        settings.Processor = options.Processor;
        settings.GpuIndex = options.GpuIndex;
        settings.Theme = options.Theme;
        db.SaveChanges();
    }
}
