using System.Text;

namespace LadderTemplates.Core;

/// <summary>Excel とは、タブ区切りの文字でやりとりする。</summary>
public static class CommentTable
{
    /// <summary>Excel のセル範囲として貼り付けられる文字にする。</summary>
    public static string ToExcel(IEnumerable<IEnumerable<string>> rows) =>
        string.Concat(rows.Select(r => string.Join('\t', r.Select(Cell)) + "\r\n"));

    private static string Cell(string s) =>
        s.IndexOfAny(['\t', '\r', '\n', '"']) < 0 ? s : $"\"{s.Replace("\"", "\"\"")}\"";

    /// <summary>コメントは1行の文字にする。</summary>
    public static string Clean(string s) =>
        string.Join(' ', s.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();

    /// <summary>X0 と X000、x0 のような書き方の違いをそろえる。</summary>
    public static string Normalize(string s, PlcSeries series) =>
        Device.TryParse(s, series, out var prefix, out _, out var n) ? prefix + n : s.ToUpperInvariant();

    /// <summary>
    /// Excel がコピーした文字を行と列に分ける。Excel は、改行やタブのあるセルだけを " で囲む。
    /// 閉じる " がないときは、普通の文字として扱う。
    /// </summary>
    public static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var i = 0;
        while (i < text.Length)
        {
            if (Quoted(text, i) is { } q) { row.Add(q.Value); i = q.End; }
            else
            {
                var end = text.IndexOfAny(['\t', '\r', '\n'], i);
                if (end < 0) end = text.Length;
                row.Add(text[i..end]);
                i = end;
            }
            if (i < text.Length && text[i] == '\t')
            {
                i++;
                if (i == text.Length) row.Add("");
                continue;
            }
            if (i < text.Length && text[i] == '\r') i++;
            if (i < text.Length && text[i] == '\n') i++;
            rows.Add(row);
            row = [];
        }
        if (row.Count > 0) rows.Add(row);
        return rows;
    }

    private static (string Value, int End)? Quoted(string text, int start)
    {
        if (text[start] != '"') return null;
        var sb = new StringBuilder();
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] != '"') { sb.Append(text[i]); continue; }
            if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; continue; }
            return i + 1 == text.Length || text[i + 1] is '\t' or '\r' or '\n' ? (sb.ToString(), i + 1) : null;
        }
        return null;
    }
}
