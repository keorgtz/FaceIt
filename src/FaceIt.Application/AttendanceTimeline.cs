using FaceIt.Domain;

namespace FaceIt.Application;

public sealed record TimelinePunch(int UserId, PunchKind Kind, DateTime OccurredUtc);

public sealed record EmployeeAttendanceTimeline(UserSummary Employee, IReadOnlyList<AttendanceTimelineDay> Days);

public sealed record AttendanceTimelineDay(DateOnly Date, IReadOnlyList<AttendanceTimelineSegment> Segments,
    IReadOnlyList<DateTimeOffset> UnmatchedExits)
{
    public TimeSpan Worked => TimeSpan.FromTicks(Segments.Where(segment => segment.Exit is not null)
        .Sum(segment => segment.Duration.Ticks));

    public TimeSpan InProgress => TimeSpan.FromTicks(Segments.Where(segment => segment.IsOngoing)
        .Sum(segment => segment.Duration.Ticks));
}

public sealed record AttendanceTimelineSegment(DateTimeOffset Entry, DateTimeOffset? Exit, double StartMinute,
    double EndMinute, TimeSpan Duration, bool EntersOnDay, bool ExitsOnDay)
{
    public bool IsOngoing { get; init; }
}

public static class AttendanceTimeline
{
    public static IReadOnlyList<AttendanceTimelineDay> Build(DateOnly start, DateTime[] boundaries,
        IEnumerable<TimelinePunch> punches, TimeZoneInfo zone, DateTime nowUtc)
    {
        var shifts = new List<(DateTime Entry, DateTime? Exit, DateTime VisibleUntil, bool IsOngoing)>();
        var unmatchedExits = new List<DateTime>();
        DateTime? entry = null;
        foreach (var punch in punches)
        {
            if (punch.Kind == PunchKind.Entry)
            {
                if (entry is { } previous)
                    shifts.Add((previous, null, punch.OccurredUtc, false));
                entry = punch.OccurredUtc;
            }
            else if (entry is { } opened)
            {
                shifts.Add((opened, punch.OccurredUtc, punch.OccurredUtc, false));
                entry = null;
            }
            else
            {
                unmatchedExits.Add(punch.OccurredUtc);
            }
        }

        if (entry is { } pending)
            shifts.Add((pending, null, nowUtc > pending ? nowUtc : pending, true));

        DateTimeOffset Local(DateTime utc) => TimeZoneInfo.ConvertTime(
            new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), zone);

        var days = new List<AttendanceTimelineDay>(boundaries.Length - 1);
        for (var i = 0; i < boundaries.Length - 1; i++)
        {
            var from = boundaries[i];
            var before = boundaries[i + 1];
            var date = start.AddDays(i);
            var segments = new List<AttendanceTimelineSegment>();
            foreach (var shift in shifts)
            {
                var enters = shift.Entry >= from && shift.Entry < before;
                var exits = shift.Exit is { } actualExit && actualExit >= from && actualExit < before;
                var clippedStart = shift.Entry >= from ? shift.Entry : from;
                var clippedEnd = shift.VisibleUntil < before ? shift.VisibleUntil : before;
                if (clippedEnd <= clippedStart && !enters && !exits)
                    continue;

                var localEntry = Local(shift.Entry);
                var localExit = shift.Exit is { } exit ? Local(exit) : (DateTimeOffset?)null;
                var wallStart = Local(clippedStart).TimeOfDay.TotalMinutes;
                var wallEnd = clippedEnd == before ? 1440 : Local(clippedEnd).TimeOfDay.TotalMinutes;
                // El reloj puede retroceder durante un turno al terminar el horario de verano.
                var startMinute = Math.Min(wallStart, wallEnd);
                var endMinute = Math.Max(wallStart, wallEnd);
                segments.Add(new AttendanceTimelineSegment(localEntry, localExit, startMinute, endMinute,
                    clippedEnd - clippedStart, enters, exits) { IsOngoing = shift.IsOngoing });
            }

            days.Add(new AttendanceTimelineDay(date, segments,
                unmatchedExits.Where(exit => exit >= from && exit < before).Select(Local).ToArray()));
        }

        return days;
    }
}
