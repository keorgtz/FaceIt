using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FaceIt.Application;
using FaceIt.Domain;
using FaceIt.Infrastructure;
using Microsoft.Win32;

namespace FaceIt.Wpf;

public partial class AttendanceReportsView : UserControl
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-MX");
    private readonly AttendanceService _service;

    internal AttendanceReportsView(AttendanceService service)
    {
        _service = service;
        InitializeComponent();
        var today = DateTime.Today.ToString("dd/MM/yyyy", Spanish);
        FromDate.Text = ThroughDate.Text = today;
        ReportMovement.ItemsSource = new[]
        {
            new MovementOption("Entradas y salidas", null),
            new MovementOption("Solo entradas", PunchKind.Entry),
            new MovementOption("Solo salidas", PunchKind.Exit)
        };
        ReportMovement.SelectedIndex = 0;
        Loaded += LoadReports;
    }

    internal bool IsBusy { get; private set; }

    private async void LoadReports(object sender, RoutedEventArgs e)
    {
        try
        {
            var selectedId = (ReportUser.SelectedItem as UserOption)?.Id;
            var users = _service.ListUsers().Select(user => new UserOption(
                $"{user.DisplayName} ({user.Username}){(user.IsActive ? "" : " · Inactivo")}", user.Id));
            var options = users.Prepend(new UserOption("Todos los usuarios", null)).ToArray();
            ReportUser.ItemsSource = options;
            ReportUser.SelectedItem = options.FirstOrDefault(option => option.Id == selectedId) ?? options[0];
            await RunReport();
        }
        catch (Exception error)
        {
            Status(UiErrors.Message(error), "ErrorBrush");
        }
    }

    private async void ApplyFilters(object sender, RoutedEventArgs e) => await RunReport();

    private async void ClearFilters(object sender, RoutedEventArgs e)
    {
        FromDate.Clear();
        ThroughDate.Clear();
        ReportUser.SelectedIndex = ReportMovement.SelectedIndex = 0;
        await RunReport();
    }

    private async void ExportPdf(object sender, RoutedEventArgs e) => await Export("pdf", "Documento PDF (*.pdf)|*.pdf",
        AttendanceReportExporter.WritePdf);

    private async void ExportCsv(object sender, RoutedEventArgs e) => await Export("csv", "Archivo CSV (*.csv)|*.csv",
        AttendanceReportExporter.WriteCsv);

    private async Task Export(string extension, string fileFilter, Action<AttendanceReport, Stream> writer)
    {
        var dialog = new SaveFileDialog
        {
            Title = $"Exportar reporte a {extension.ToUpperInvariant()}",
            FileName = $"asistencia-{DateTime.Today:yyyy-MM-dd}",
            DefaultExt = "." + extension,
            Filter = fileFilter,
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;
        if (!Path.GetExtension(dialog.FileName).Equals("." + extension, StringComparison.OrdinalIgnoreCase))
        {
            Status($"Elige un archivo con extensión .{extension}.", "ErrorBrush");
            return;
        }
        await RunReport(report => SaveFile(dialog.FileName, report, writer), Path.GetFileName(dialog.FileName));
    }

    private async Task RunReport(Action<AttendanceReport>? export = null, string? outputName = null)
    {
        if (IsBusy)
            return;
        IsBusy = true;
        FiltersPanel.IsEnabled = ReportActions.IsEnabled = false;
        try
        {
            var query = new AttendanceFilter(ReadDate(FromDate.Text, "inicial"), ReadDate(ThroughDate.Text, "final"),
                (ReportUser.SelectedItem as UserOption)?.Id, (ReportMovement.SelectedItem as MovementOption)?.Kind);
            Status(export is null ? "Consultando registros…" : "Exportando reporte…", "MutedBrush");
            var result = await Task.Run(() =>
            {
                var report = _service.GetAttendanceReport(query);
                var rows = report.Entries.Select(entry => new AttendanceCardRow(entry.DisplayName, entry.Username,
                    report.LocalTime(entry).DateTime, entry.Kind, entry.Method)).ToArray();
                export?.Invoke(report);
                return (Rows: rows, Entries: report.Entries.Count(entry => entry.Kind == PunchKind.Entry));
            });
            ReportRows.ItemsSource = result.Rows;
            var totals = result.Rows.Length == 0
                ? "No hay registros con estos filtros."
                : $"{result.Rows.Length} registros · {result.Entries} entradas · {result.Rows.Length - result.Entries} salidas";
            Status(outputName is null ? totals : $"{totals} · Guardado en {outputName}",
                outputName is null ? "MutedBrush" : "SuccessBrush");
        }
        catch (Exception error)
        {
            ReportRows.ItemsSource = null;
            Status(UiErrors.Message(error), "ErrorBrush");
        }
        finally
        {
            IsBusy = false;
            FiltersPanel.IsEnabled = ReportActions.IsEnabled = true;
        }
    }

    private static DateOnly? ReadDate(string input, string field)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;
        if (DateOnly.TryParseExact(input.Trim(), ["d/M/yyyy", "yyyy-MM-dd"], Spanish, DateTimeStyles.None, out var date))
            return date;
        throw new AttendanceException($"Ingresa una fecha {field} válida con formato DD/MM/AAAA.");
    }

    private static void SaveFile(string path, AttendanceReport report, Action<AttendanceReport, Stream> writer)
    {
        var directory = Path.GetDirectoryName(path)!;
        var temporary = Path.Combine(directory, $".faceit-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                writer(report, stream);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private void Status(string text, string brush)
    {
        ReportStatus.SetResourceReference(TextBlock.ForegroundProperty, brush);
        ReportStatus.Text = text;
    }

    private sealed record UserOption(string Label, int? Id);
    private sealed record MovementOption(string Label, PunchKind? Kind);
}
