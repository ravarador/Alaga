using System.Text;

namespace Alaga.Web.Children.Import;

/// <summary>One line of a spreadsheet: its line number in the file (the header is line 1) and its cells.</summary>
public sealed record CsvRow(int Line, IReadOnlyList<string> Cells);

/// <summary>
/// Reads a spreadsheet saved as CSV, the way Excel writes it: fields separated by commas (or by
/// semicolons, which Excel uses in locales whose decimal mark is a comma), fields with a
/// separator, quote or line break inside double quotes, and a quote inside a field doubled
/// (RFC 4180). Excel's "CSV UTF-8" starts with a byte order mark; its plain "CSV" on Windows is
/// in the Windows-1252 code page, so bytes that aren't valid UTF-8 are read as that.
/// </summary>
public static class CsvFile
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    static CsvFile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Decode(byte[] bytes)
    {
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            return StrictUtf8.GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    /// <summary>The rows of the file, skipping lines that are empty or hold only empty cells.</summary>
    public static IReadOnlyList<CsvRow> Read(string text)
    {
        var separator = SeparatorOf(text);
        var rows = new List<CsvRow>();
        var cells = new List<string>();
        var field = new StringBuilder();
        var line = 1;
        var rowLine = 1;
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }
                    field.Append(c);
                }
                continue;
            }

            if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == separator)
            {
                cells.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
                cells.Add(field.ToString());
                field.Clear();
                AddRow(rows, rowLine, cells);
                cells = [];
                line++;
                rowLine = line;
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || cells.Count > 0)
        {
            cells.Add(field.ToString());
            AddRow(rows, rowLine, cells);
        }
        return rows;
    }

    private static void AddRow(List<CsvRow> rows, int line, List<string> cells)
    {
        if (cells.Any(c => !string.IsNullOrWhiteSpace(c)))
        {
            rows.Add(new CsvRow(line, cells.Select(c => c.Trim()).ToList()));
        }
    }

    /// <summary>A semicolon when the first line has more semicolons than commas, otherwise a comma.</summary>
    private static char SeparatorOf(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        var first = end < 0 ? text : text[..end];
        return first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
    }
}
