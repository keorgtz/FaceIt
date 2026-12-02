using FaceIt.Application;
using FaceIt.Infrastructure;
using FaceIt.Web.Data;
using PdfSharp.Fonts;

namespace FaceIt.Web.Services;

public static class Exports
{
    private static readonly Lazy<bool> Fonts = new(() =>
    {
        GlobalFontSettings.FontResolver = new ReportFonts();
        return true;
    });

    public static byte[] Csv(PunchRow[] rows, string timeZone)
    {
        using var result = new MemoryStream();
        AttendanceReportExporter.WriteCsv(Create(rows, timeZone, "", new(null, null, null, null)), result);
        return result.ToArray();
    }

    public static byte[] Pdf(PunchRow[] rows, Business business, AttendanceFilter filters)
    {
        _ = Fonts.Value;
        using var result = new MemoryStream();
        AttendanceReportExporter.WritePdf(Create(rows, business.TimeZoneId, business.Name, filters), result);
        return result.ToArray();
    }

    private static AttendanceReport Create(PunchRow[] rows, string timeZone, string business, AttendanceFilter filters)
    {
        var zone = Attendance.Zone(timeZone);
        var entries = rows.Select((row, index) => new AttendanceReportEntry(index + 1, row.AccountId, row.Name, row.Username,
            row.Kind, row.Method, row.OccurredUtc)).ToArray();
        var name = filters.UserId is null ? null : rows.FirstOrDefault()?.Name ?? "Usuario seleccionado";
        return new AttendanceReport(filters, name, business, zone,
            TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone), entries);
    }

    private sealed class ReportFonts : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
            new(isBold ? "report-bold" : "report-regular", false, isItalic);

        public byte[] GetFont(string faceName)
        {
            var bold = faceName == "report-bold";
            var path = OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), bold ? "segoeuib.ttf" : "segoeui.ttf")
                : Path.Combine("/usr/share/fonts/truetype/dejavu", bold ? "DejaVuSans-Bold.ttf" : "DejaVuSans.ttf");
            return File.ReadAllBytes(path);
        }
    }
}
