using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace XrmPocket.Api.Tools;

public sealed record XlsxExportRequest(string[]? Columns, List<List<JsonElement>>? Rows, string? FileName, List<List<string?>>? Links);

public static class XlsxExport
{
    private const int MaxRows = 200_000;
    private const int MaxColumns = 200;
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static void MapXlsxExport(this WebApplication app)
    {
        app.MapPost("/api/export/xlsx", (XlsxExportRequest request) =>
        {
            var columns = request.Columns ?? [];
            var rows = request.Rows ?? [];
            if (columns.Length == 0 || columns.Length > MaxColumns)
                return Results.BadRequest(new { error = $"Een export heeft 1 tot {MaxColumns} kolommen nodig." });
            if (rows.Count > MaxRows)
                return Results.BadRequest(new { error = $"Te veel rijen om te exporteren (maximaal {MaxRows:N0})." });

            var bytes = Build(columns, rows, request.Links ?? []);
            var name = SafeFileName(request.FileName);
            return Results.File(bytes, ContentType, name);
        });
    }

    public static byte[] Build(string[] columns, List<List<JsonElement>> rows, List<List<string?>> links)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml",
                """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>""");
            Write(zip, "_rels/.rels",
                """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Write(zip, "xl/workbook.xml",
                """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Resultaat" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Write(zip, "xl/_rels/workbook.xml.rels",
                """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""");
            Write(zip, "xl/worksheets/sheet1.xml", SheetXml(columns, rows, links));
        }
        return memory.ToArray();
    }

    private static string SheetXml(string[] columns, List<List<JsonElement>> rows, List<List<string?>> links)
    {
        var sheet = new StringBuilder();
        sheet.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
        sheet.Append($"<row r=\"1\">");
        for (var c = 0; c < columns.Length; c++)
            AppendText(sheet, $"{ColumnName(c)}1", columns[c]);
        sheet.Append("</row>");

        for (var r = 0; r < rows.Count; r++)
        {
            var rowNumber = r + 2;
            sheet.Append($"<row r=\"{rowNumber}\">");
            var cells = rows[r];
            var rowLinks = r < links.Count ? links[r] : [];
            for (var c = 0; c < Math.Min(cells.Count, columns.Length); c++)
            {
                var link = c < rowLinks.Count ? rowLinks[c] : null;
                var reference = $"{ColumnName(c)}{rowNumber}";
                if (!string.IsNullOrWhiteSpace(link) && link.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    AppendLink(sheet, reference, cells[c], link);
                else
                    AppendCell(sheet, reference, cells[c]);
            }
            sheet.Append("</row>");
        }

        sheet.Append("</sheetData></worksheet>");
        return sheet.ToString();
    }

    private static void AppendLink(StringBuilder sheet, string reference, JsonElement value, string link)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            _ => link,
        };
        var formula = $"HYPERLINK(\"{Excel(link)}\",\"{Excel(text)}\")";
        sheet.Append($"<c r=\"{reference}\" t=\"str\"><f>{Escape(formula)}</f><v>{Escape(text)}</v></c>");
    }

    private static string Excel(string text) => text.Replace("\"", "\"\"");

    private static void AppendCell(StringBuilder sheet, string reference, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                sheet.Append($"<c r=\"{reference}\"><v>{value.GetRawText()}</v></c>");
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                sheet.Append($"<c r=\"{reference}\" t=\"b\"><v>{(value.ValueKind == JsonValueKind.True ? 1 : 0)}</v></c>");
                break;
            case JsonValueKind.String:
                AppendText(sheet, reference, value.GetString() ?? "");
                break;
            default:
                break;
        }
    }

    private static void AppendText(StringBuilder sheet, string reference, string text)
    {
        sheet.Append($"<c r=\"{reference}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>");
    }

    private static string Escape(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch == '\t' || ch == '\n' || ch == '\r' || ch >= 0x20) clean.Append(ch);
        }
        return System.Security.SecurityElement.Escape(clean.ToString()) ?? "";
    }

    private static string ColumnName(int index)
    {
        var name = "";
        index++;
        while (index > 0)
        {
            var remainder = (index - 1) % 26;
            name = (char)('A' + remainder) + name;
            index = (index - 1) / 26;
        }
        return name;
    }

    private static void Write(ZipArchive zip, string path, string content)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string SafeFileName(string? name)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? $"resultaat-{DateTime.Now:yyyyMMdd-HHmm}" : name.Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(invalid, '_');
        return baseName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? baseName : baseName + ".xlsx";
    }
}
