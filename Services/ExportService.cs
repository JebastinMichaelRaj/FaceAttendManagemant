using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace FaceAttend.Services;

public interface IExportService
{
    byte[] ToCsv(string[] headers, IEnumerable<object?[]> rows);
    byte[] ToXlsx(string sheetName, string title, string[] headers, IEnumerable<object?[]> rows);
}

public sealed class ExportService : IExportService
{
    public byte[] ToCsv(string[] headers, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', headers.Select(Escape)));
        foreach (var r in rows) sb.AppendLine(string.Join(',', r.Select(v => Escape(Format(v)))));
        return new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();   // BOM so Excel reads UTF-8
    }

    public byte[] ToXlsx(string sheetName, string title, string[] headers, IEnumerable<object?[]> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheetName.Length > 31 ? sheetName[..31] : sheetName);
        ws.Cell(1, 1).Value = title;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        const int headerRow = 3;
        for (var c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#4F46E5");
        }
        var row = headerRow + 1;
        foreach (var r in rows)
        {
            for (var c = 0; c < r.Length; c++)
            {
                var cell = ws.Cell(row, c + 1);
                switch (r[c])
                {
                    case null: break;
                    case DateTime d: cell.Value = d; cell.Style.DateFormat.Format = d.TimeOfDay == TimeSpan.Zero ? "yyyy-mm-dd" : "yyyy-mm-dd hh:mm"; break;
                    case TimeSpan t: cell.Value = t.ToString(@"hh\:mm"); break;
                    case int i: cell.Value = i; break;
                    case long l: cell.Value = l; break;
                    case decimal m: cell.Value = m; break;
                    case double db: cell.Value = db; break;
                    default: cell.Value = r[c]!.ToString(); break;
                }
            }
            row++;
        }
        ws.SheetView.FreezeRows(headerRow);
        if (row > headerRow + 1) ws.Range(headerRow, 1, row - 1, headers.Length).SetAutoFilter();
        ws.Columns().AdjustToContents(1, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static string Format(object? v) => v switch
    {
        null => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        TimeSpan t => t.ToString(@"hh\:mm"),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };

    private static string Escape(string s)
    {
        // prevent CSV/Excel formula injection from user-supplied names
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@') s = "'" + s;
        return s.Contains(',') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
