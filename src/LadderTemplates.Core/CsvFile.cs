using System.Text;

namespace LadderTemplates.Core;

/// <summary>
/// GX Works3 のラベルと構造体の画面で読み書きできる CSV。
/// 書式は GX Works3 オペレーティングマニュアル (SH-081214) による。UTF-16LE (BOMあり)、タブ区切り、全項目を " で囲む、行末は CR+LF。
/// </summary>
public static class CsvFile
{
    public static void Write(string path, string content) =>
        File.WriteAllText(path, content, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));

    internal static string Decode(byte[] b)
    {
        if (b is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        if (b is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(b); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932).GetString(b);
        }
    }

    internal static List<List<string>> SplitRows(string text)
    {
        var delimiter = text.Contains('\t') ? '\t' : ',';
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == delimiter) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = []; }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }
}
