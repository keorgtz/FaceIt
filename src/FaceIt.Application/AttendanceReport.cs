using FaceIt.Domain;

namespace FaceIt.Application;

public sealed record AttendanceFilter(DateOnly? From, DateOnly? Through, int? UserId, PunchKind? Kind);

public sealed record AttendanceReportEntry(int Id, int UserId, string DisplayName, string Username, PunchKind Kind,
    PunchMethod Method, DateTime OccurredUtc) : IAttendanceItem;

public sealed record AttendanceReport(AttendanceFilter Filters, string? SelectedUser, string StationName,
    TimeZoneInfo TimeZone, DateTimeOffset GeneratedAt, IReadOnlyList<AttendanceReportEntry> Entries)
{
    public DateTimeOffset LocalTime(AttendanceReportEntry entry) =>
        TimeZoneInfo.ConvertTime(new DateTimeOffset(entry.OccurredUtc, TimeSpan.Zero), TimeZone);
}
