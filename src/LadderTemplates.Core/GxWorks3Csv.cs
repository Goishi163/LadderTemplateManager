using System.Text;

namespace LadderTemplates.Core;

/// <summary>
/// GX Works3 の [編集]→[ファイルのインポート] で読める CSV を扱う。
/// 書式は GX Works3 オペレーティングマニュアル (SH-081214)「ラダープログラムのインポート/エクスポート」による。
/// UTF-16LE (BOMあり)、タブ区切り、全項目を " で囲む、行末は CR+LF、最後に END 命令。
/// </summary>
public static class GxWorks3Csv
{
    private static readonly string[] Header =
        ["ステップ番号", "行間ステートメント", "命令", "I/O(デバイス)", "空欄", "PIステートメント", "ノート"];

    public static string Build(string projectName, string moduleInfo, IEnumerable<LadderLine> lines)
    {
        var sb = new StringBuilder();
        void Row(params string[] cells) =>
            sb.Append(string.Join('\t', cells.Select(c => $"\"{c.Replace("\"", "\"\"")}\""))).Append("\r\n");

        Row(projectName);
        Row("機種情報:", moduleInfo);
        Row(Header);

        // 番号はマニュアルの記載例と同じく行ごとの連番にする
        var n = 0;
        void Body(string statement = "", string op = "", string io = "", string pi = "", string note = "") =>
            Row((n++).ToString(), statement, op, io, "", pi, note);

        foreach (var l in lines)
        {
            if (l.IsStatement) Body(statement: l.Note);
            else if (l.IsPointer) Body(op: l.Mnemonic, pi: l.Note);
            else if (l.IsFbParam) Row("", "", $"{l.Mnemonic} {l.Args[0]}", "", "", "", "");
            else if (l.Mnemonic == "FBCALL") Body(op: $"FBCALL {l.Args[0]} ({string.Join(' ', l.Args.Skip(1))})", note: l.Note);
            else if (l.Mnemonic == "FUNCALL") Body(op: l.ToString());
            else if (l.Args.Count == 0) Body(op: l.Mnemonic, note: l.Note);
            else
                for (var i = 0; i < l.Args.Count; i++)
                    Body(op: i == 0 ? l.Mnemonic : "", io: l.Args[i],
                        note: i == l.Args.Count - 1 ? l.Note : "");
        }
        Body(op: "END");
        return sb.ToString();
    }

    public static void Write(string path, string content) =>
        File.WriteAllText(path, content, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));

    public sealed record ReadResult(string ModuleInfo, string Body);

    public static ReadResult Read(byte[] bytes)
    {
        var rows = SplitRows(Decode(bytes));
        var headerIndex = rows.FindIndex(r => r.Any(c => c.Trim() is "命令" or "Instruction"));
        if (headerIndex < 0)
            throw new LadderFormatException(
                "ラダーのCSVではないようです。GX Works3のラダーエディタで[編集]→[ファイルへエクスポート]から保存したCSVを選んでください。");

        var header = rows[headerIndex].Select(c => c.Trim()).ToList();
        int Col(params string[] names) => header.FindIndex(h => names.Contains(h));
        int statementCol = Col("行間ステートメント", "Line Statement"), opCol = Col("命令", "Instruction"),
            ioCol = Col("I/O(デバイス)", "I/O (Device)"), piCol = Col("PIステートメント", "PI Statement", "P/I Statement"),
            noteCol = Col("ノート", "Note");

        var module = rows.Take(headerIndex).FirstOrDefault(r => r.Count > 1 && r[0].TrimEnd().EndsWith(':'))?[1].Trim() ?? "";

        var lines = new List<LadderLine>();
        void AppendToLast(Func<LadderLine, LadderLine> edit)
        {
            if (lines.Count > 0 && !lines[^1].IsStatement) lines[^1] = edit(lines[^1]);
        }

        foreach (var row in rows.Skip(headerIndex + 1))
        {
            string Cell(int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
            // マニュアルではセル内の改行は最初の行だけが有効
            string statement = Cell(statementCol).ReplaceLineEndings("\n").Split('\n')[0],
                op = Cell(opCol), io = Cell(ioCol), note = Cell(piCol) + Cell(noteCol);

            if (statement.Length > 0) lines.Add(new(0, "", [], statement));
            if (op.StartsWith("STB") || op.StartsWith("<STB"))
                throw new LadderFormatException("インラインSTを含むラダーには対応していません。その部分を除いてからエクスポートしてください。");

            if (op.StartsWith(';')) { lines.Add(new(0, "", [], op[1..].Trim())); continue; }
            if (op.StartsWith('[') || op.StartsWith('<'))
            {
                var text = op[1..].TrimEnd(']', '>');
                AppendToLast(l => l with { Note = text });
                continue;
            }
            if (op.Length > 0)
            {
                var (code, opNote) = InstructionList.SplitNote(op);
                var tokens = InstructionList.Tokenize(code);
                if (tokens[0].Equals("END", StringComparison.OrdinalIgnoreCase)) break;
                lines.Add(InstructionList.Create(0, tokens, opNote));
            }
            if (io.Length > 0)
            {
                var (code, ioNote) = InstructionList.SplitNote(io);
                AppendToLast(l => l with
                {
                    Args = [.. l.Args, .. InstructionList.Tokenize(code)],
                    Note = ioNote.Length > 0 ? ioNote : l.Note,
                });
            }
            if (note.Length > 0) AppendToLast(l => l with { Note = note });
        }
        if (lines.Count == 0) throw new LadderFormatException("CSVの中に命令がありませんでした。");
        return new(module, InstructionList.ToText(lines));
    }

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
