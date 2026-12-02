using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FaceIt.Application;
using FaceIt.Domain;
using FaceIt.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace FaceIt.Web.Services;

public sealed record ModeChoice(string Label, PunchKind? Kind);
public sealed record PunchRow(long Id, int AccountId, string Name, string Username, PunchKind Kind, PunchMethod Method, DateTime OccurredUtc);
public sealed record StaffRow(int Id, string Username, string Name, WebRole Role, bool Active, bool Face);
public sealed record ScheduleRow(StaffRow Staff, IReadOnlyList<AttendanceTimelineDay> Days);
public sealed record Overview(int People, int Entries, int Exits);

public sealed class Attendance(FaceItDb db, TimeProvider clock, Accounts accounts, IDistributedCache cache, ILogger<Attendance> log)
{
    public static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-MX");
    public static readonly ModeChoice[] Movements = [new("Entradas y salidas", null), new("Solo entradas", PunchKind.Entry), new("Solo salidas", PunchKind.Exit)];

    public async Task<Punch> Record(StationSession station, SessionAccount actor, PunchKind kind, PunchMethod method, Guid requestId,
        byte[]? expectedTemplate, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Businesses\" WHERE \"Id\" = {actor.BusinessId} FOR SHARE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Accounts\" WHERE \"BusinessId\" = {actor.BusinessId} AND \"Id\" = {actor.Id} FOR UPDATE", ct);
        var current = await db.Accounts.AsNoTracking().Include(x => x.Business).SingleOrDefaultAsync(x =>
            x.BusinessId == actor.BusinessId && x.Id == actor.Id, ct);
        if (current is not { IsActive: true, Business.IsActive: true } || current.SessionVersion != actor.SessionVersion)
            throw new WebRuleException("Tu sesión cambió. Vuelve a iniciar sesión.");
        if (!accounts.CanUse(current.Business))
            throw new WebRuleException("El negocio no tiene una licencia vigente.");
        if (station.BusinessId != current.BusinessId || station.EnrollmentVersion != current.Business.EnrollmentVersion)
            throw new WebRuleException("El reloj perdió la vinculación. Vuelve a vincular el dispositivo.");
        if (method == PunchMethod.Face && (!current.Business.FaceEnabled || current.ProtectedFace is null ||
            expectedTemplate is null || !current.ProtectedFace.AsSpan().SequenceEqual(expectedTemplate)))
            throw new WebRuleException("El registro facial cambió. Intenta de nuevo.");

        var ownPunches = db.Punches.Where(x => x.BusinessId == actor.BusinessId && x.AccountId == actor.Id);
        var saved = await ownPunches.SingleOrDefaultAsync(x => x.RequestId == requestId, ct);
        if (saved is not null)
        {
            if (saved.Kind != kind || saved.Method != method)
                throw new WebRuleException("Esta solicitud ya se usó para registrar otro movimiento.");
            return saved;
        }
        var previous = await ownPunches.OrderByDescending(x => x.Id).Select(x => (PunchKind?)x.Kind).FirstOrDefaultAsync(ct);
        if (!AttendanceRecord.CanFollow(kind, previous))
            throw new WebRuleException(kind == PunchKind.Entry ? "Ya tienes una entrada abierta." : "Registra una entrada antes de marcar salida.");

        var punch = new Punch { BusinessId = actor.BusinessId, AccountId = actor.Id, Kind = kind, Method = method,
            RequestId = requestId, OccurredUtc = clock.GetUtcNow().UtcDateTime };
        db.Punches.Add(punch);
        db.AuditUserId = actor.Id;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await Invalidate(actor.BusinessId, CancellationToken.None);
        return punch;
    }

    public Task<StaffRow[]> Staff(int businessId, CancellationToken ct) => db.Accounts.AsNoTracking()
        .Where(x => x.BusinessId == businessId).OrderBy(x => x.DisplayName).ThenBy(x => x.Id)
        .Select(x => new StaffRow(x.Id, x.Username, x.DisplayName, x.Role, x.IsActive, x.ProtectedFace != null)).ToArrayAsync(ct);

    public Task<PunchRow[]> Report(int businessId, string zoneName, DateOnly from, DateOnly through,
        int? account, PunchKind? movement, int limit, CancellationToken ct)
    {
        if (from > through || through.DayNumber - from.DayNumber > 365 || through == DateOnly.MaxValue)
            throw new WebRuleException("Selecciona un rango de fechas de hasta 366 días.");
        var zone = Zone(zoneName);
        var after = Start(from, zone);
        var before = Start(through.AddDays(1), zone);
        var query = db.Punches.AsNoTracking().Where(x => x.BusinessId == businessId && x.OccurredUtc >= after && x.OccurredUtc < before);
        if (account is { } person) query = query.Where(x => x.AccountId == person);
        if (movement is { } kind) query = query.Where(x => x.Kind == kind);
        return query.OrderByDescending(x => x.OccurredUtc).ThenByDescending(x => x.Id).Take(limit)
            .Select(x => new PunchRow(x.Id, x.AccountId, x.Account.DisplayName, x.Account.Username, x.Kind, x.Method, x.OccurredUtc)).ToArrayAsync(ct);
    }

    public async Task<ScheduleRow[]> Timeline(int businessId, string zoneName, DateOnly from, int days,
        int? account, CancellationToken ct)
    {
        if (days < 1 || days > 31 || from.DayNumber > DateOnly.MaxValue.DayNumber - days)
            throw new WebRuleException("Selecciona un periodo válido.");
        var zone = Zone(zoneName);
        var boundaries = Enumerable.Range(0, days + 1).Select(i => Start(from.AddDays(i), zone)).ToArray();
        var first = boundaries[0];
        var last = boundaries[^1];
        var people = db.Accounts.AsNoTracking().Where(x => x.BusinessId == businessId);
        var all = db.Punches.AsNoTracking().Where(x => x.BusinessId == businessId);
        if (account is { } person)
        {
            people = people.Where(x => x.Id == person);
            all = all.Where(x => x.AccountId == person);
        }
        var previous = people.Select(user => all.Where(x => x.AccountId == user.Id && x.OccurredUtc < first)
            .OrderByDescending(x => x.OccurredUtc).ThenByDescending(x => x.Id).Select(x => (long?)x.Id).FirstOrDefault());
        var next = people.Select(user => all.Where(x => x.AccountId == user.Id && x.OccurredUtc >= last)
            .OrderBy(x => x.OccurredUtc).ThenBy(x => x.Id).Select(x => (long?)x.Id).FirstOrDefault());
        var events = await all.Where(x => (x.OccurredUtc >= first && x.OccurredUtc < last) || previous.Contains(x.Id) || next.Contains(x.Id))
            .OrderBy(x => x.OccurredUtc).ThenBy(x => x.Id).Select(x => new TimelinePunch(x.AccountId, x.Kind, x.OccurredUtc)).ToArrayAsync(ct);
        var lookup = events.ToLookup(x => x.UserId);
        var staff = await people.OrderBy(x => x.DisplayName).ThenBy(x => x.Id)
            .Select(x => new StaffRow(x.Id, x.Username, x.DisplayName, x.Role, x.IsActive, x.ProtectedFace != null)).ToArrayAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        return staff.Select(person => new ScheduleRow(person, AttendanceTimeline.Build(from, boundaries, lookup[person.Id], zone, now))).ToArray();
    }

    public async Task<Overview> GetOverview(int businessId, string zoneName, CancellationToken ct)
    {
        var key = CacheKey(businessId);
        try
        {
            if (await cache.GetStringAsync(key, ct) is { } value && JsonSerializer.Deserialize<Overview>(value) is { } summary)
                return summary;
        }
        catch (RedisException failure) { log.LogWarning(failure, "Could not read FaceIt overview from Redis"); }
        var zone = Zone(zoneName);
        var today = LocalToday(zoneName);
        var start = Start(today, zone);
        var end = Start(today.AddDays(1), zone);
        var counts = await db.Punches.Where(x => x.BusinessId == businessId && x.OccurredUtc >= start && x.OccurredUtc < end)
            .GroupBy(x => x.Kind).Select(rows => new { Kind = rows.Key, Count = rows.Count() }).ToDictionaryAsync(x => x.Kind, x => x.Count, ct);
        var staff = await db.Accounts.CountAsync(x => x.BusinessId == businessId && x.IsActive, ct);
        var result = new Overview(staff, counts.GetValueOrDefault(PunchKind.Entry), counts.GetValueOrDefault(PunchKind.Exit));
        try { await cache.SetStringAsync(key, JsonSerializer.Serialize(result), new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(20) }, ct); }
        catch (RedisException failure) { log.LogWarning(failure, "Could not write FaceIt overview to Redis"); }
        return result;
    }

    public async Task Invalidate(int businessId, CancellationToken ct)
    {
        try { await cache.RemoveAsync(CacheKey(businessId), ct); }
        catch (RedisException failure) { log.LogWarning(failure, "Could not refresh FaceIt overview in Redis"); }
    }

    public DateOnly LocalToday(string zoneName) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Zone(zoneName)).DateTime);
    public static TimeZoneInfo Zone(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);
    public static DateTime Local(DateTime utc, string zoneName) => TimeZoneInfo.ConvertTimeFromUtc(utc, Zone(zoneName));
    public static string Kind(PunchKind kind) => kind == PunchKind.Entry ? "Entrada" : "Salida";
    public static string Method(PunchMethod method) => method == PunchMethod.Face ? "Rostro" : "Contraseña";
    private static string CacheKey(int businessId) => $"overview:v1:{businessId}";

    private static DateTime Start(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        return zone.IsAmbiguousTime(local) ? new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime
            : TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}

public sealed class AttemptLimits(IConnectionMultiplexer redis)
{
    private const string Increment = "local n = redis.call('INCR', KEYS[1]); if n == 1 then redis.call('PEXPIRE', KEYS[1], ARGV[1]) end; return n";

    public async Task<bool> Allow(string scope, string value, int attempts, int seconds)
    {
        var key = $"faceit:limits:v1:{scope}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))}";
        var count = await redis.GetDatabase().ScriptEvaluateAsync(Increment, [key], [seconds * 1000]);
        return (long)count <= attempts;
    }
}
