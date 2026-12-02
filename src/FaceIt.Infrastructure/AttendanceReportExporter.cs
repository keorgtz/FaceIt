using System.Globalization;
using System.Text;
using FaceIt.Application;
using FaceIt.Domain;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;

namespace FaceIt.Infrastructure;

public static class AttendanceReportExporter
{
    private static readonly string[] ColumnHeaders = ["Fecha y hora local", "Persona", "Usuario", "Movimiento", "Método"];
    private static readonly Color Navy = Color.FromRgb(10, 22, 40);
    private static readonly Color Blue = Color.FromRgb(21, 101, 192);
    private static readonly Color Muted = Color.FromRgb(66, 84, 111);

    public static void WriteCsv(AttendanceReport report, Stream destination)
    {
        using var writer = new StreamWriter(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            leaveOpen: true) { NewLine = "\r\n" };
        WriteCsvRow(writer, ColumnHeaders);
        foreach (var entry in report.Entries)
        {
            WriteCsvRow(writer,
            [
                report.LocalTime(entry).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                ProtectSpreadsheetText(entry.DisplayName),
                ProtectSpreadsheetText(entry.Username),
                MovementText(entry.Kind),
                entry.Method == PunchMethod.Password ? "Contraseña" : "Rostro"
            ]);
        }
    }

    public static void WritePdf(AttendanceReport report, Stream destination)
    {
        var document = new Document();
        document.Info.Title = "Reporte de asistencia";
        document.Info.Author = "KeorSoft";
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Segoe UI";
        normal.Font.Size = Unit.FromPoint(9);
        normal.Font.Color = Navy;
        normal.ParagraphFormat.SpaceAfter = Unit.Zero;

        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.Letter;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.7);
        section.PageSetup.FooterDistance = Unit.FromCentimeter(0.8);

        var brand = section.AddParagraph("FACEIT  /  KEORSOFT");
        brand.Format.Font.Bold = true;
        brand.Format.Font.Color = Blue;
        brand.Format.SpaceAfter = Unit.FromPoint(6);

        var title = section.AddParagraph("Reporte de asistencia");
        title.Format.Font.Bold = true;
        title.Format.Font.Size = Unit.FromPoint(24);
        title.Format.SpaceAfter = Unit.FromPoint(9);
        var details = section.AddParagraph();
        details.Format.Font.Color = Muted;
        details.AddText($"Estación: {report.StationName}");
        details.AddLineBreak();
        details.AddText($"Periodo: {DescribePeriod(report.Filters)}");
        details.AddLineBreak();
        details.AddText($"Usuario: {report.SelectedUser ?? "Todos"}");
        details.AddLineBreak();
        details.AddText($"Movimientos: {(report.Filters.Kind is { } movement ? MovementText(movement) : "Entradas y salidas")}");
        details.AddLineBreak();
        details.AddText($"Hora local: {report.TimeZone.Id}  |  Generado: {report.GeneratedAt:dd/MM/yyyy HH:mm}");
        details.Format.SpaceAfter = Unit.FromPoint(11);

        var entries = report.Entries.Count(row => row.Kind == PunchKind.Entry);
        var summary = section.AddParagraph($"Registros: {report.Entries.Count}  |  Entradas: {entries}  |  Salidas: {report.Entries.Count - entries}");
        summary.Format.Font.Bold = true;
        summary.Format.SpaceAfter = Unit.FromPoint(10);
        summary.Format.KeepWithNext = true;

        var footer = section.Footers.Primary.AddParagraph("Endevour FaceIt · KeorSoft     |     Página ");
        footer.Format.Alignment = ParagraphAlignment.Right;
        footer.Format.Font.Size = Unit.FromPoint(8);
        footer.Format.Font.Color = Muted;
        footer.AddPageField();
        footer.AddText(" de ");
        footer.AddNumPagesField();

        if (report.Entries.Count == 0)
            section.AddParagraph("No se encontraron registros con estos filtros.");
        else
            AddTable(section, report);

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        pdf.Save(destination, closeStream: false);
    }

    private static void AddTable(Section section, AttendanceReport report)
    {
        var table = section.AddTable();
        table.Rows.LeftIndent = Unit.Zero;
        table.Rows.VerticalAlignment = VerticalAlignment.Center;
        table.Format.LineSpacing = Unit.FromPoint(11.5);
        table.Format.LineSpacingRule = LineSpacingRule.Exactly;
        table.Borders.Bottom.Color = Color.FromRgb(215, 225, 240);
        table.Borders.Bottom.Width = Unit.FromPoint(0.5);
        foreach (var width in new[] { 4.0, 5.4, 3.3, 2.7, 3.1 })
            table.AddColumn(Unit.FromCentimeter(width));

        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Format.Font.Bold = true;
        header.Format.Font.Color = Colors.White;
        header.Shading.Color = Navy;
        header.TopPadding = header.BottomPadding = Unit.FromPoint(6);
        for (var index = 0; index < ColumnHeaders.Length; index++)
            header.Cells[index].AddParagraph(ColumnHeaders[index]);

        using var metrics = XGraphics.CreateMeasureContext(new XSize(612, 792), XGraphicsUnit.Point, XPageDirection.Downwards);
        var font = new XFont("Segoe UI", 9);
        var nameWidth = table.Columns[1].Width.Point - 9;
        var usernameWidth = table.Columns[2].Width.Point - 9;
        for (var index = 0; index < report.Entries.Count; index++)
        {
            var entry = report.Entries[index];
            var row = table.AddRow();
            row.TopPadding = row.BottomPadding = Unit.FromPoint(4);
            if (index % 2 == 0)
                row.Shading.Color = Color.FromRgb(244, 248, 255);
            var time = report.LocalTime(entry);
            var timeCell = row[0].AddParagraph(time.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture));
            if (report.TimeZone.IsAmbiguousTime(time.DateTime))
            {
                timeCell.AddLineBreak();
                timeCell.AddText("UTC" + time.ToString("zzz", CultureInfo.InvariantCulture));
            }
            AddWrappedText(row[1].AddParagraph(), entry.DisplayName, metrics, font, nameWidth);
            AddWrappedText(row[2].AddParagraph(), entry.Username, metrics, font, usernameWidth);
            row[3].AddParagraph(MovementText(entry.Kind));
            row[4].AddParagraph(entry.Method == PunchMethod.Password ? "Contraseña" : "Rostro");
        }
    }

    private static void AddWrappedText(Paragraph paragraph, string text, XGraphics metrics, XFont font, double width)
    {
        var words = text.Split(' ');
        for (var wordIndex = 0; wordIndex < words.Length; wordIndex++)
        {
            if (wordIndex > 0)
                paragraph.AddText(" ");
            var word = words[wordIndex];
            if (metrics.MeasureString(word, font).Width <= width)
            {
                paragraph.AddText(word);
                continue;
            }

            var token = new StringInfo(word);
            for (var offset = 0; offset < token.LengthInTextElements;)
            {
                if (offset > 0)
                    paragraph.AddLineBreak();
                var length = token.LengthInTextElements - offset;
                while (length > 1 && metrics.MeasureString(token.SubstringByTextElements(offset, length), font).Width > width)
                    length--;
                paragraph.AddText(token.SubstringByTextElements(offset, length));
                offset += length;
            }
        }
    }

    private static string DescribePeriod(AttendanceFilter filter) => (filter.From, filter.Through) switch
    {
        ({ } from, { } through) when from == through => $"{from:dd/MM/yyyy}",
        ({ } from, { } through) => $"Del {from:dd/MM/yyyy} al {through:dd/MM/yyyy}",
        ({ } from, null) => $"Desde el {from:dd/MM/yyyy}",
        (null, { } through) => $"Hasta el {through:dd/MM/yyyy}",
        _ => "Todas las fechas"
    };

    private static string MovementText(PunchKind kind) => kind == PunchKind.Entry ? "Entrada" : "Salida";

    private static string ProtectSpreadsheetText(string value)
    {
        var trimmed = value.TrimStart();
        return trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@' ? "'" + value : value;
    }

    private static void WriteCsvRow(TextWriter writer, IEnumerable<string> cells) =>
        writer.WriteLine(string.Join(",", cells.Select(value => "\"" + value.Replace("\"", "\"\"") + "\"")));
}
