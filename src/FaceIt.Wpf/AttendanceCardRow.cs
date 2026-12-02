using System.Globalization;
using FaceIt.Domain;

namespace FaceIt.Wpf;

internal sealed record AttendanceCardRow(string DisplayName, string? Username, DateTime LocalDateTime, PunchKind Kind,
    PunchMethod PunchMethod)
{
    public string LocalTime => LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
    public bool IsExit => Kind == PunchKind.Exit;
    public string Movement => IsExit ? "Salida" : "Entrada";
    public string Method => PunchMethod == PunchMethod.Password ? "Contraseña" : "Rostro";
    public string Summary => $"{DisplayName}, {Username} {LocalTime}, {Movement}, {Method}";
}
