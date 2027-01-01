using System.Text;
using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>変換表の1行。</summary>
/// <param name="Label">ラベル名。構造体と配列は、Cyl1.Open や Data[0] のように、メンバと要素まで書く</param>
public sealed record MapRow(string Label, string Device, string DataType, string Comment);

/// <summary>
/// ラベルと実デバイスの変換表。CSV のファイルに書き出し、別のテンプレートで読み込むと、同じラベルに同じ番号が付く。
/// </summary>
public sealed partial class DeviceMap
{
    public const string Extension = ".csv";
    private static readonly string[] Headers = ["ラベル", "デバイス", "データ型", "コメント"];

    public List<MapRow> Rows { get; }
    private readonly Dictionary<string, MapRow> _byLabel = [];
    private (PlcSeries Series, HashSet<string> Cells)? _cells;

    public DeviceMap(IEnumerable<MapRow> rows)
    {
        Rows = [.. rows];
        foreach (var r in Rows.Where(r => r.Device.Length > 0)) _byLabel.TryAdd(r.Label, r); // 同じラベルが2行あれば、先の行を使う
    }

    public MapRow? Find(string label) => _byLabel.GetValueOrDefault(label);

    /// <summary>表にあるすべてのラベルが使うデバイスを、1点ずつ並べたもの。</summary>
    public HashSet<string> Cells(PlcSeries series)
    {
        if (_cells is not { } c || c.Series != series)
            _cells = c = (series, [.. _byLabel.Values.SelectMany(r => LabelAssignment.Cells(r.Device, SizeOf(r.DataType), series))]);
        return c.Cells;
    }

    /// <summary>データ型から決まる点数。文字列は、終わりの印の分も入れたワード数。わからなければ1。</summary>
    public static int SizeOf(string dataType)
    {
        if (DataKind.Of(dataType) is not { } kind) return 1;
        if (kind.Size > 0) return kind.Size;
        if (!kind.IsWord) return 1;
        // 長さを書いていない文字列は32文字
        var length = LengthRegex().Match(dataType) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) ? n : 32;
        return dataType.Contains("WSTRING", StringComparison.OrdinalIgnoreCase) || dataType.Contains("Unicode", StringComparison.OrdinalIgnoreCase) ? length + 1 : length / 2 + 1;
    }

    /// <summary>種類ごとに、表で使っている番号の次。M や D のように、いちばん多く使っている記号で決める。決められなければ空。</summary>
    public string NextOf(string kind, PlcSeries series)
    {
        var found = new List<(string Prefix, string Device, int Last)>();
        foreach (var r in _byLabel.Values)
        {
            if (!Device.TryParse(r.Device, series, out var prefix, out _, out var n)) continue; // D100.0 や K4M0 の続きは決めない
            // 入出力と、番号ごとに役割の決まっているデバイスには、続けて割り付けない
            if (prefix is "X" or "Y" or "DX" or "DY" or "SM" or "SD" or "SB" or "SW" or "Z" or "LZ" || LabelAssignment.Check(r.Device, new(kind, 1), series, out _) != null) continue;
            if (kind == "ビット" && prefix is "T" or "ST" or "C" or "LT" or "LST" or "LC") continue;
            found.Add((prefix, r.Device, n + SizeOf(r.DataType) - 1));
        }
        if (found.GroupBy(f => f.Prefix).MaxBy(g => g.Count()) is not { } most) return "";
        var last = most.MaxBy(f => f.Last);
        Device.TryParse(last.Device, series, out _, out _, out var number);
        try { return Device.Add(last.Device, last.Last - number + 1, series); }
        catch (LadderFormatException) { return ""; }
    }

    /// <summary>表の中の、使えない行と、重なっている番号。</summary>
    public List<string> FindProblems(PlcSeries series)
    {
        var problems = new List<string>();
        foreach (var g in Rows.Where(r => r.Device.Length > 0).GroupBy(r => r.Label).Where(g => g.Select(r => r.Device.ToUpperInvariant()).Distinct().Count() > 1))
            problems.Add($"{g.Key} が2行以上あり、番号が違います。{g.First().Device} を使います");
        var owners = new Dictionary<string, string>();
        foreach (var r in _byLabel.Values)
        {
            if (LabelAssignment.Check(r.Device, DataKind.Of(r.DataType) ?? DataKind.Unknown, series, out _) is { } error) { problems.Add($"{r.Label} の {r.Device}: {error}"); continue; }
            var cells = LabelAssignment.Cells(r.Device, SizeOf(r.DataType), series);
            var other = cells.Select(c => owners.GetValueOrDefault(c) ?? (c.Contains('.') ? owners.GetValueOrDefault(c[..c.IndexOf('.')]) : null)).FirstOrDefault(o => o != null);
            if (other != null) problems.Add($"{r.Label} の {r.Device} は、{other} と重なっています");
            foreach (var c in cells) owners.TryAdd(c, r.Label);
        }
        return problems;
    }

    /// <summary>書き出すときに最初に入れておくファイル名。「Cylinder.csv」のように構造体名にし、2種類以上なら「Cylinderほか1件.csv」とする。構造体がなければ、ラベル名で同じ形にする。</summary>
    /// <param name="labels">番号の決まったラベルと、その構造体の名前。構造体でなければ空</param>
    public static string FileNameOf(IEnumerable<(string Label, string Struct)> labels)
    {
        var all = labels.ToList();
        var names = all.Select(l => l.Struct).Where(s => s.Length > 0).Distinct().ToList();
        if (names.Count == 0) names = all.Select(l => l.Label).Distinct().ToList();
        if (names.Count == 0) return "変換表" + Extension;
        var name = string.Concat(names[0].Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.');
        if (name.Length > 80) name = name[..80];
        return name + (names.Count > 1 ? $"ほか{names.Count - 1}件" : "") + Extension;
    }

    /// <summary>Excel でそのまま開けるよう、BOM 付きの UTF-8 にする。</summary>
    public byte[] ToCsv() =>
        [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(string.Concat(Rows.Select(r => new[] { r.Label, r.Device, r.DataType, r.Comment }).Prepend(Headers)
            .Select(r => string.Join(',', r.Select(Cell)) + "\r\n")))];

    private static string Cell(string s) => s.IndexOfAny([',', '"', '\r', '\n', '\t']) < 0 ? s : $"\"{s.Replace("\"", "\"\"")}\"";

    /// <summary>CSV を読む。Excel で保存し直すと文字コードや区切りが変わることがあるので、UTF-8、UTF-16、シフト JIS と、カンマ、タブのどれでも読む。</summary>
    public static DeviceMap Parse(byte[] file)
    {
        var rows = ReadCsv(Decode(file)).Select(r => r.Select(CommentTable.Clean).ToList()).ToList();
        var header = rows.FindIndex(r => r.Contains(Headers[0]) && r.Contains(Headers[1]));
        if (header < 0) throw new LadderFormatException("変換表ではないようです。1行目に「ラベル」と「デバイス」の見出しがあるCSVファイルを選んでください。");
        var columns = Headers.Select(h => rows[header].IndexOf(h)).ToArray();
        string At(List<string> r, int i) => columns[i] is var c && c >= 0 && c < r.Count ? r[c] : "";
        return new(rows.Skip(header + 1).Where(r => At(r, 0).Length > 0).Select(r => new MapRow(At(r, 0), At(r, 1).ToUpperInvariant(), At(r, 2), At(r, 3))));
    }

    private static string Decode(byte[] file)
    {
        if (file.AsSpan().StartsWith(Encoding.Unicode.Preamble)) return Encoding.Unicode.GetString(file, 2, file.Length - 2);
        var skip = file.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(file, skip, file.Length - skip); }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(file); }
    }

    private static List<List<string>> ReadCsv(string text)
    {
        var first = text.IndexOf('\n') is var n && n >= 0 ? text[..n] : text;
        var separator = first.Contains('\t') ? '\t' : !first.Contains(',') && first.Contains(';') ? ';' : ',';
        List<List<string>> rows = [[]];
        var cell = new StringBuilder();
        bool quoted = false, wasQuoted = false;
        void EndCell() { rows[^1].Add(cell.ToString()); cell.Clear(); wasQuoted = false; }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0 && !wasQuoted) quoted = wasQuoted = true;
            else if (c == separator) EndCell();
            else if (c == '\n') { EndCell(); rows.Add([]); }
            else if (c != '\r') cell.Append(c);
        }
        EndCell();
        return rows;
    }

    [GeneratedRegex(@"\((\d+)\)")] private static partial Regex LengthRegex();
}
