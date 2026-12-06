using ClosedXML.Excel;
using Aria.Domain.Primitives;

namespace Aria.Infrastructure.Reports;

public static class ExcelReportExporter
{
    public static byte[] ExportTable(string sheetTitle, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheetTitle.Length > 31 ? sheetTitle[..31] : sheetTitle);
        ws.RightToLeft = true;
        ws.Style.Font.FontName = "Tahoma";

        for (var c = 0; c < headers.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F172A");
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            for (var c = 0; c < row.Count; c++)
            {
                var val = row[c];
                var cell = ws.Cell(r + 2, c + 1);
                if (val is long l) cell.Value = l;
                else if (val is int i) cell.Value = i;
                else if (val is decimal d) cell.Value = d;
                else if (val is DateOnly dt) cell.Value = JalaliDateConverter.FormatJalaliDate(dt);
                else cell.Value = val?.ToString() ?? string.Empty;
            }
        }

        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
