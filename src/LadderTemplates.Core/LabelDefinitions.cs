using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>ラベルエディタか構造体エディタの1行。</summary>
public sealed class LabelDefinition
{
    public string Name { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Class { get; set; } = "";
    /// <summary>割付け(デバイス/ラベル)。グローバルラベルだけにある。</summary>
    public string Device { get; set; } = "";
    public string Initial { get; set; } = "";
    public string Constant { get; set; } = "";
    public string Comment { get; set; } = "";
    /// <summary>簡易表示の表から読んだもの。クラス、割付け、初期値、定数がわからない。</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsSimple { get; set; }

    public bool IsGlobal => Class.StartsWith("VAR_GLOBAL", StringComparison.OrdinalIgnoreCase);
    public LabelDefinition Copy() => (LabelDefinition)MemberwiseClone();
}

public sealed class StructDefinition
{
    public string Name { get; set; } = "";
    public List<LabelDefinition> Members { get; set; } = [];
    public StructDefinition Copy() => new() { Name = Name, Members = Members.Select(m => m.Copy()).ToList() };
}

/// <summary>
/// ラベルと構造体の定義を、GX Works3 のラベルエディタとやりとりする。
/// 列の名前と並びは GX Works3 オペレーティングマニュアル (SH-081214)「5.2 ラベルの登録」の画面による。
/// ラベルエディタへは表のまま貼り付けられる (同 付録「サンプルプログラムを使用する方法」)。
/// CSV は、GX Works3 1.130 が書き出した実物と同じ形にする。
/// </summary>
public static class LabelTable
{
    public const string NameHeader = "ラベル名", TypeHeader = "データ型", ClassHeader = "クラス", DeviceHeader = "割付け(デバイス/ラベル)",
        InitialHeader = "初期値", ConstantHeader = "定数", CommentHeader = "コメント", JapaneseHeader = "Japanese/日本語", AccessHeader = "外部機器からのアクセス";

    /// <summary>GX Works3 1.130 が書き出す CSV の列。取り込むときは、見出しの合う列だけが使われる。</summary>
    private static readonly string[] CsvHeader =
    [
        ClassHeader, NameHeader, TypeHeader, ConstantHeader, InitialHeader, DeviceHeader, "アドレス", CommentHeader, "コメント2", "コメント3", "コメント4", "コメント5",
        JapaneseHeader, "English", "Chinese Simplified/简体中文", "Korean/한국어", "Chinese Traditional/繁體中文", "German/Deutsch", "Italian/Italiano",
        "Reserved1", "Reserved2", "Reserved3", "Reserved4", "備考", "システムラベルの関連", "システムラベル名", "属性",
    ];

    /// <summary>画面での型の名前と、CSV での名前。時間、倍精度実数、Unicode の文字列、ポインタ、カウンタと、タイマの残りは、予約語の一覧 (SH-081214 付4) で確かめた。ほかは実物の CSV と同じ。</summary>
    private static readonly (string Screen, string Csv)[] TypeNames =
    [
        ("ビット", "BOOL"), ("ワード[符号付き]", "INT"), ("ダブルワード[符号付き]", "DINT"), ("ワード[符号なし]/ビット列[16ビット]", "WORD"),
        ("ダブルワード[符号なし]/ビット列[32ビット]", "DWORD"), ("単精度実数", "REAL"), ("倍精度実数", "LREAL"), ("時間", "TIME"), ("文字列", "STRING"),
        ("文字列[Unicode]", "WSTRING"), ("ポインタ", "POINTER"), ("タイマ", "TIMER"), ("積算タイマ", "RETENTIVETIMER"), ("ロングタイマ", "LTIMER"),
        ("ロング積算タイマ", "LRETENTIVETIMER"), ("カウンタ", "COUNTER"), ("ロングカウンタ", "LCOUNTER"),
    ];

    /// <summary>「ARRAY [0..9] OF BOOL」を「ビット(0..9)」に、「STRING[32]」を「文字列(32)」にする。知らない型 (構造体や FB) はそのまま。</summary>
    public static string ToScreenType(string type)
    {
        type = type.Trim();
        var array = Regex.Match(type, @"^ARRAY\s*\[([^\]]+)\]\s*OF\s+(.+)$", RegexOptions.IgnoreCase);
        if (array.Success) return $"{ToScreenType(array.Groups[2].Value)}({array.Groups[1].Value.Trim()})";
        var m = Regex.Match(type, @"^(STRING|WSTRING)\[(\d+)\]$", RegexOptions.IgnoreCase);
        var (name, size) = m.Success ? (m.Groups[1].Value, $"({m.Groups[2].Value})") : (type, "");
        return TypeNames.FirstOrDefault(n => n.Csv.Equals(name, StringComparison.OrdinalIgnoreCase)).Screen is { } screen ? screen + size : type;
    }

    public static string ToCsvType(string type)
    {
        type = type.Trim();
        var array = Regex.Match(type, @"^(.+)\(([^()]*\.\.[^()]*)\)$");
        if (array.Success) return $"ARRAY [{array.Groups[2].Value.Trim()}] OF {ToCsvType(array.Groups[1].Value)}";
        var m = Regex.Match(type, @"^(文字列|文字列\[Unicode\])\((\d+)\)$");
        var (name, size) = m.Success ? (m.Groups[1].Value, $"[{m.Groups[2].Value}]") : (type, "");
        return TypeNames.FirstOrDefault(n => n.Screen == name).Csv is { } csv ? csv + size : type;
    }

    private static readonly string[] BasicTypes =
    [
        "ビット", "ワード", "ダブルワード", "単精度実数", "倍精度実数", "時間", "文字列", "ポインタ", "タイマ", "カウンタ", "ロングカウンタ", "積算タイマ",
        "ロング積算タイマ", "ロングタイマ", "POINTER", "TIMER", "RETENTIVETIMER", "LTIMER", "LRETENTIVETIMER", "COUNTER", "LCOUNTER", "BOOL", "INT", "DINT", "WORD", "DWORD", "UINT", "UDINT", "REAL", "LREAL", "TIME", "STRING", "WSTRING",
    ];

    /// <summary>「STRUCT1(0..1)」や「ワード[符号付き](0..9)」から、配列の範囲などを除いた型の名前。</summary>
    public static string TypeName(string dataType) => dataType.Split('(')[0].Trim();
    public static bool IsBasicType(string dataType) => BasicTypes.Contains(TypeName(dataType).Split('[')[0].Trim().ToUpperInvariant());

    /// <summary>貼り付けた表を読む。見出しの行があれば見出しで、なければ「VAR…」と書かれたクラスの列を目印に並びを決める。</summary>
    public static List<LabelDefinition> Parse(string text) => Read(CommentTable.Parse(text));

    /// <summary>GX Works3 のラベルエディタからエクスポートした CSV を読む。</summary>
    public static List<LabelDefinition> ReadCsv(byte[] bytes)
    {
        var rows = CsvFile.SplitRows(CsvFile.Decode(bytes));
        if (!rows.Any(IsHeader)) throw new LadderFormatException("ラベルのCSVではないようです。「ラベル名」と「データ型」の列があるファイルを選んでください。");
        var labels = Read(rows);
        foreach (var l in labels) l.DataType = ToScreenType(l.DataType);
        return labels;
    }

    private static bool IsHeader(List<string> row) => row.Any(c => c.Trim() == NameHeader) && row.Any(c => c.Trim() == TypeHeader);
    private static bool IsClass(string s) => s.Trim() is var c && (c == "VAR" || c.StartsWith("VAR_"));

    private static List<LabelDefinition> Read(List<List<string>> rows)
    {
        int name = 0, type = 1, cls = 2, device = -1, initial = -1, constant = -1, comment = -1, second = -1;
        var header = rows.FindIndex(IsHeader);
        if (header >= 0)
        {
            var titles = rows[header].Select(c => c.Trim()).ToList();
            int Col(params string[] names) => titles.FindIndex(t => names.Contains(t));
            (name, type, cls, device, initial, constant) = (Col(NameHeader), Col(TypeHeader), Col(ClassHeader), Col(DeviceHeader), Col(InitialHeader), Col(ConstantHeader));
            comment = titles.FindIndex(t => t.StartsWith("Japanese/") || t.EndsWith("(表示対象)"));
            second = Col(CommentHeader);
            rows = rows.Skip(header + 1).ToList();
        }
        else
        {
            // 簡易表示の表は「ラベル名、データ型、コメント」。グローバルラベルは、最後に外部機器からのアクセス (0 か 1) が付く
            var columns = rows.Select(r => r.Count).DefaultIfEmpty(0).Max();
            if (columns is 3 or 4 && !rows.Any(r => r.Any(IsClass)))
            {
                var isGlobal = columns == 4 && rows.All(r => r.Count < 4 || r[3].Trim() is "0" or "1");
                if (columns == 3 || isGlobal)
                    return rows.Where(r => CommentTable.Clean(r[0]).Length > 0).Select(r => new LabelDefinition
                    {
                        Name = CommentTable.Clean(r[0]), DataType = r.Count > 1 ? CommentTable.Clean(r[1]) : "", Comment = r.Count > 2 ? CommentTable.Clean(r[2]) : "",
                        Class = isGlobal ? "VAR_GLOBAL" : "", IsSimple = true,
                    }).ToList();
            }
            // 行番号も一緒にコピーされていれば、その分だけ右へずれる
            var found = rows.Select(r => r.FindIndex(IsClass)).Where(i => i >= 2).DefaultIfEmpty(2).GroupBy(i => i).MaxBy(g => g.Count())!.Key;
            (name, type, cls) = (found - 2, found - 1, found);
            var global = rows.Any(r => r.Count > cls && r[cls].Trim().StartsWith("VAR_GLOBAL"));
            if (global) device = cls + 1;
            (initial, constant, comment) = (cls + (global ? 2 : 1), cls + (global ? 3 : 2), cls + (global ? 4 : 3));
        }
        var result = new List<LabelDefinition>();
        foreach (var row in rows)
        {
            string Cell(int i) => i >= 0 && i < row.Count ? CommentTable.Clean(row[i]) : "";
            if (Cell(name).Length == 0) continue;
            result.Add(new()
            {
                Name = Cell(name), DataType = Cell(type), Class = Cell(cls), Device = Cell(device) is var d && d == "詳細設定" ? "" : d,
                Initial = Cell(initial), Constant = Cell(constant), Comment = Cell(comment) is { Length: > 0 } c ? c : Cell(second),
            });
        }
        return result;
    }

    /// <summary>
    /// ラベルの画面 (詳細表示) で行をコピーしたときと同じ並び。グローバルラベルには割付けの列があり、
    /// コメントの後に 備考、システムラベルの関連、システムラベル名、属性、外部機器からのアクセス が続く。
    /// </summary>
    public static List<string[]> ToRows(IEnumerable<LabelDefinition> labels, bool global) => labels.Select(l => global
        ? new[] { l.Name, l.DataType, l.Class, l.Device, l.Initial, l.Constant, l.Comment, "", "", "", "", "0" }
        : [l.Name, l.DataType, l.Class, l.Initial, l.Constant, l.Comment]).ToList();

    /// <summary>GX Works3 が書き出すものと同じ形の CSV。</summary>
    public static string BuildCsv(IEnumerable<LabelDefinition> labels, bool global)
    {
        string[] header = global ? [.. CsvHeader, AccessHeader] : CsvHeader;
        return string.Concat(labels.Select(l => header.Select(h => h switch
            {
                ClassHeader => l.Class,
                NameHeader => l.Name,
                TypeHeader => ToCsvType(l.DataType),
                ConstantHeader => l.Constant,
                InitialHeader => l.Initial,
                DeviceHeader => global ? l.Device : "",
                JapaneseHeader => l.Comment,
                AccessHeader => "0",
                _ => "",
            }).ToArray()).Prepend(header).Prepend(["（プロジェクト未設定）"])
            .Select(r => string.Join('\t', r.Select(c => $"\"{c.Replace("\"", "\"\"")}\"")) + "\n"));
    }

    /// <summary>
    /// 使うときに変えたラベル名を、定義にも反映する。Cyl1 を Cyl2 に変えたら、Cyl1 の定義を Cyl2 として出す。
    /// 1つの定義を2つの名前で使っていれば2行になり、デバイスに変えたラベルは出さない。
    /// </summary>
    /// <param name="used">回路で使うラベルの、登録したときの名前と、いまの値。</param>
    public static List<(LabelDefinition Source, LabelDefinition Result)> Resolve(IEnumerable<LabelDefinition> labels, IReadOnlyCollection<(string Original, string Value)> used)
    {
        var result = new List<(LabelDefinition, LabelDefinition)>();
        foreach (var l in labels)
        {
            var values = used.Where(u => Label.BaseName(u.Original) == l.Name).ToList();
            var names = values.Count == 0 ? [l.Name]
                : values.Where(v => Label.IsLabel(v.Value)).Select(v => Label.BaseName(v.Value)).Distinct().ToList();
            foreach (var name in names.Where(n => !result.Any(r => r.Item2.Name == n)))
            {
                var copy = l.Copy();
                copy.Name = name;
                result.Add((l, copy));
            }
        }
        return result;
    }

    /// <summary>
    /// 貼り付けた文字が、ラベルの表か。1列だけなら、ふつうにセルへ貼り付ける。
    /// </summary>
    public static bool LooksLikeTable(string text) => CommentTable.Parse(text).Any(r => r.Count >= 2);

    /// <summary>同じ名前の行は中身を置き換え、ない行は足す。</summary>
    public static void Merge(List<LabelDefinition> labels, IEnumerable<LabelDefinition> added)
    {
        foreach (var l in added)
        {
            var i = labels.FindIndex(x => x.Name == l.Name);
            // 簡易表示の表にない列は、いまの値を残す
            if (i >= 0 && l.IsSimple)
            {
                if (l.Class.Length == 0) l.Class = labels[i].Class;
                (l.Device, l.Initial, l.Constant) = (labels[i].Device, labels[i].Initial, labels[i].Constant);
            }
            if (i >= 0) labels[i] = l; else labels.Add(l);
        }
    }

    /// <summary>
    /// 回路の中で、ラベル、構造体、FB を使っているか。FB のインスタンス名と FB の入出力 (FB_1.IN1) は、ラベルや構造体には数えない。
    /// </summary>
    public static (bool Labels, bool Structs, bool Fbs) FindUses(string body, IEnumerable<TemplateVariable> variables)
    {
        var lines = InstructionList.Parse(body);
        var instances = lines.Where(l => l.IsFbCall).SelectMany(l => l.Args.Skip(1)).ToHashSet();
        var keys = variables.Where(v => Label.IsLabel(v.Default)).Select(v => "{" + v.Name + "}").Where(k => !instances.Contains(k)).ToList();
        var args = lines.SelectMany(l => l.Operands).ToList();
        return (args.Any(a => keys.Any(k => a == k || a.StartsWith(k + "."))),
            args.Any(a => keys.Any(k => a.StartsWith(k + ".") && !Label.IsBit(a[k.Length..]))), lines.Any(l => l.IsFbCall));
    }

    /// <summary>回路の中の FB の呼び出し。</summary>
    public static List<(string Type, string Instance, string Inputs, string Outputs)> FindFbs(IReadOnlyList<LadderLine> lines) =>
        lines.Select((l, i) => (l, i)).Where(p => p.l.IsFbCall && p.l.Args.Count > 0).Select(p =>
        {
            var ps = lines.Skip(p.i + 1).TakeWhile(l => l.IsFbParam).ToList();
            string Names(string other) => string.Join("、", ps.Where(l => !l.Args[0].StartsWith(other)).Select(l => l.Mnemonic));
            return (p.l.Args[0], string.Join(' ', p.l.Args.Skip(1)), Names("OUT:"), Names("IN:"));
        }).ToList();

    /// <summary>回路での使い方から、確かにわかるデータ型だけを返す。わからなければ空。</summary>
    public static string GuessType(IReadOnlyList<LadderLine> lines, string variable, string root, IReadOnlyList<StructDefinition> structs)
    {
        var key = "{" + variable + "}";
        if (lines.FirstOrDefault(l => l.IsFbCall && l.Args.Contains(key)) is { } call) return call.Args[0];
        if (root.Contains('[')) return "";
        if (lines.Any(l => l.Args.Count == 1 && l.Args[0] == key && (l.Mnemonic is "OUT" or "SET" or "RST" or "PLS" or "PLF" || LadderDiagram.IsBitContact(l.Mnemonic))))
            return "ビット";
        var members = lines.SelectMany(l => l.Args).Where(a => a.StartsWith(key + ".")).Select(a => Label.BaseName(a[(key.Length + 1)..].Split('.')[0])).Distinct().ToList();
        return members.Count > 0 && structs.Where(s => members.All(m => s.Members.Any(x => x.Name == m))).ToList() is [var only] ? only.Name : "";
    }
}
