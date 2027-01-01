using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>ラベルのデータ型を、どの種類のデバイスをいくつ使うかで表したもの。</summary>
/// <param name="Name">"ビット"、"ワード"、またはタイマなどのデバイス記号。空なら、データ型がわからない。</param>
/// <param name="Size">デバイスの点数。わからなければ 0。</param>
public sealed record DataKind(string Name, int Size)
{
    public static readonly DataKind Unknown = new("", 0), Bit = new("ビット", 1), Word = new("ワード", 1);
    public bool IsBit => Name == "ビット";
    public bool IsWord => Name == "ワード";
    /// <summary>T、C、ST など、決まった種類のデバイスだけを使うもの。</summary>
    public bool IsFixed => Name.Length > 0 && !IsBit && !IsWord;

    /// <summary>基本のデータ型から決める。構造体や FB なら null。</summary>
    public static DataKind? Of(string dataType)
    {
        if (!LabelTable.IsBasicType(dataType)) return null;
        return LabelTable.TypeName(dataType).Split('[')[0].Trim().ToUpperInvariant() switch
        {
            "ビット" or "BOOL" => Bit,
            "ワード" or "INT" or "WORD" or "UINT" => Word,
            "ダブルワード" or "DINT" or "DWORD" or "UDINT" or "単精度実数" or "REAL" or "時間" or "TIME" => new("ワード", 2),
            "倍精度実数" or "LREAL" => new("ワード", 4),
            "文字列" or "STRING" or "WSTRING" => new("ワード", 0),
            "タイマ" => new("T", 1), "カウンタ" => new("C", 1), "積算タイマ" => new("ST", 1),
            "ロングタイマ" => new("LT", 1), "ロングカウンタ" => new("LC", 1), "ロング積算タイマ" => new("LST", 1),
            _ => Unknown,
        };
    }
}

/// <summary>ラベルか構造体のメンバ1つに割り付けるデバイス。</summary>
public sealed class AssignEntry
{
    /// <summary>本文での書き方。{n}.Open など。ラベル名を変えても、入力した番号を引き継ぐために使う。</summary>
    public required string Key { get; init; }
    /// <summary>いまのラベル名。Cyl1.Open など。</summary>
    public string Name { get; internal set; } = "";
    /// <summary>ラベル本体の名前。Cyl1 など。</summary>
    public string Root { get; internal set; } = "";
    public string DataType { get; internal set; } = "";
    /// <summary>構造体なら、その名前。</summary>
    public string StructName { get; internal set; } = "";
    public DataKind Kind { get; internal set; } = DataKind.Unknown;
    /// <summary>ラベルの先頭からの位置。決められなければ null。</summary>
    public int? Offset { get; internal set; }
    internal int Index { get; set; }
    /// <summary>K4 のような桁の指定でまとめて使う点数。なければ 0。</summary>
    public int Points { get; internal set; }
    public string DefinitionComment { get; internal set; } = "";

    /// <summary>利用者が入力した文字。null なら自動。</summary>
    public string? Typed { get; set; }
    public string Device { get; internal set; } = "";
    public string Error { get; internal set; } = "";
    public string Status { get; internal set; } = "";
    public bool IsWarning { get; internal set; }
}

/// <summary>同じ種類のラベルを、まとめて続きの番号に割り付けるときの先頭。</summary>
public sealed class AssignStart(string kind)
{
    /// <summary>DataKind の名前。</summary>
    public string Kind => kind;
    /// <summary>利用者が入力した文字。空なら、まとめて割り付けない。</summary>
    public string Typed { get; set; } = "";
    /// <summary>確かめた先頭のデバイス。使えなければ空。</summary>
    public string Device { get; internal set; } = "";
    public string Error { get; internal set; } = "";
    /// <summary>使う範囲。M100～M107 など。</summary>
    public string Range { get; internal set; } = "";
    internal int Used { get; set; }
}

/// <summary>
/// ラベルを使う回路を、実デバイスの回路に置き換える。
/// 定義に割付けがあればそれを使い、なければ先頭のメンバに入れた番号から、定義の並び順に続きの番号を付ける。
/// </summary>
public sealed partial class LabelAssignment(IReadOnlyList<StructDefinition> structs, bool usesFbs)
{
    private const int MaxElements = 20000;

    [GeneratedRegex(@"\((-?\d+)\.\.(-?\d+)\)\s*$")] private static partial Regex RangeRegex();
    [GeneratedRegex(@"\[[^\]]*\]")] private static partial Regex IndexRegex();

    private sealed record Leaf(DataKind Kind, int? Offset, string DataType, string Comment, string StructName, int Index);
    private readonly Dictionary<string, Dictionary<string, Leaf>?> _expanded = [];
    private readonly Dictionary<string, AssignEntry> _entries = [];
    private readonly Dictionary<string, string> _devices = []; // 引数のラベル → 実デバイス

    public List<AssignEntry> Rows { get; private set; } = [];
    /// <summary>まとめて割り付けられる種類。定義で割り付けてあるラベルしかない種類は入らない。</summary>
    public List<AssignStart> Starts { get; private set; } = [];
    private readonly Dictionary<string, AssignStart> _starts = [];
    /// <summary>ラベルのまま残る FB のインスタンス。</summary>
    public List<string> Instances { get; private set; } = [];

    /// <param name="raw">変数のままの命令</param>
    /// <param name="lines">ラベル名を入れた後の命令。raw と同じ並び。</param>
    /// <param name="used">回路で直接使っているデバイス。重なりを調べる。</param>
    public void Update(IReadOnlyList<LadderLine> raw, IReadOnlyList<LadderLine> lines, IReadOnlyCollection<LabelDefinition> labels, IEnumerable<string> used, PlcSeries series)
    {
        _devices.Clear();
        var instances = lines.Where(l => l.IsFbCall).SelectMany(l => l.Args.Skip(1)).ToList();
        var rows = new List<AssignEntry>();
        var uses = new List<(string Arg, AssignEntry Row, string Suffix, string Digit)>();
        foreach (var (r, l) in raw.Zip(lines))
        {
            if (l.IsPointer) continue;
            foreach (var (rawKey, full) in r.Operands.Zip(l.Operands))
            {
                if (full.Contains('{') || !Label.IsLabel(full)) continue;
                // Cyl.K4Open は、ビットのメンバ Open から16点。「K4Open」という名前の定義があれば、そちらとみなす
                var (key, arg, digit) = (rawKey, full, "");
                if (!HasName(full, labels))
                    (key, arg) = (Label.RemoveDigit(rawKey, l, out _), Label.RemoveDigit(full, l, out digit));
                if (!Label.TryParse(arg, out var root, out _)) continue;
                var name = Label.BaseName(root);
                if (instances.Any(i => i == root || Label.BaseName(i) == name)) continue;
                if (uses.Any(u => u.Arg == full)) continue;
                var label = labels.FirstOrDefault(d => d.Name == name);
                var leaves = label == null || label.DataType.Length == 0 ? null : Expand(label.DataType);
                // 回路に FBCALL として現れない FB (GX Works3 からコピーした回路) のインスタンス
                if (leaves == null && usesFbs && label is { DataType.Length: > 0 }) { instances.Add(name); continue; }
                var (leaf, suffix) = Find(leaves, arg[name.Length..]);
                var target = arg[..(arg.Length - suffix.Length)];
                var row = rows.FirstOrDefault(e => e.Name == target);
                if (row == null)
                {
                    var k = key.EndsWith(suffix) ? key[..(key.Length - suffix.Length)] : key;
                    if (!_entries.TryGetValue(k, out row) || rows.Contains(row)) _entries[k] = row = new() { Key = k };
                    (row.Name, row.Root, row.Offset) = (target, name, leaf?.Offset);
                    row.Kind = leaf?.Kind ?? (digit.Length > 0 ? DataKind.Bit : suffix.Length > 0 ? DataKind.Word : l.IsBitUse ? DataKind.Bit : DataKind.Unknown);
                    row.Index = leaf?.Index ?? int.MaxValue;
                    (row.DataType, row.StructName) = (leaf?.DataType ?? "", leaf?.StructName ?? "");
                    row.DefinitionComment = leaf == null ? label?.Comment ?? "" : leaf.StructName.Length > 0 ? leaf.Comment : label!.Comment;
                    row.Points = 0;
                    rows.Add(row);
                }
                if (digit.Length > 0) row.Points = Math.Max(row.Points, (digit[1] - '0') * 4);
                uses.Add((full, row, suffix, digit));
            }
        }
        Instances = instances.Distinct().ToList();
        // 登録したラベルとメンバの並び順に出す。種類ごとに見れば、先頭に近いものから並ぶ
        var roots = labels.Select(l => l.Name).Concat(rows.Select(r => r.Root)).Distinct().ToList();
        Rows = rows.OrderBy(r => r.StructName.Length > 0).ThenBy(r => roots.IndexOf(r.Root)).ThenBy(r => r.Index).ToList();

        var starts = new List<AssignStart>();
        foreach (var group in Rows.GroupBy(r => (r.Root, r.Kind.Name)))
        {
            var label = labels.FirstOrDefault(d => d.Name == group.Key.Root);
            var fixedStart = label == null || group.First().StructName.Length > 0 ? "" : StartOf(label);
            var (places, size) = fixedStart.Length > 0 ? ([], 0) : Place(label, group.Key.Name, group);
            AssignStart? start = null;
            if (places.Count > 0)
            {
                start = starts.FirstOrDefault(s => s.Kind == group.Key.Name);
                if (start == null)
                {
                    if (!_starts.TryGetValue(group.Key.Name, out start)) _starts[group.Key.Name] = start = new(group.Key.Name);
                    CheckStart(start, series);
                    starts.Add(start);
                }
            }
            AssignEntry? master = null;
            foreach (var r in group)
            {
                string auto = "", autoStatus = "";
                if (fixedStart.Length > 0)
                    (auto, autoStatus) = (r.Offset is > 0 ? Next(fixedStart, r.Offset.Value, series) : r.Offset == 0 || r.Offset == null && r.Name == r.Root ? fixedStart : "", "定義の割付け");
                else if (master != null && r.Offset != null && master.Error.Length == 0 && master.Device.Length > 0 && (master.Typed != null || start is not { Device.Length: > 0 }))
                    (auto, autoStatus) = (Next(master.Device, r.Offset.Value - master.Offset!.Value, series), $"自動({master.Name} の続き)");
                else if (start is { Device.Length: > 0 } && places.TryGetValue(r, out var place))
                    (auto, autoStatus) = (Next(start.Device, start.Used + place, series), "一括");
                Assign(r, auto, autoStatus, series);
                if (r.Points > 0 && r.Error.Length == 0) r.Status = $"{r.Points}点まとめて使用" + (r.Status.Length > 0 ? $"、{r.Status}" : "");
                if (master is { Device.Length: 0 } && r.Offset != null && r.Device.Length == 0) r.Error = $"{master.Name} を入れると自動で決まります";
                if (master == null && r.Offset != null && r.Kind.Name.Length > 0) master = r;
            }
            // 個別に変えたラベルの分も空けておく。1つ直しただけで、ほかのラベルの番号がずれないようにするため
            if (start != null) start.Used += size;
        }
        foreach (var s in starts.Where(s => s.Device.Length > 0))
            s.Range = Next(s.Device, s.Used - 1, series) is { Length: > 0 } last ? last == s.Device ? last : $"{s.Device}～{last}" : "";
        Starts = [.. starts.OrderBy(s => s.Kind switch { "ビット" => 0, "ワード" => 1, _ => 2 })];
        WarnOverlaps(used, series);

        foreach (var (arg, row, suffix, digit) in uses)
            if (row.Error.Length == 0 && (digit.Length > 0 ? Gather(row, digit, suffix, series) : Join(row, suffix, series)) is { } device) _devices[arg] = device;
            else if (row.Error.Length == 0) row.Error = $"{arg} を表せるデバイスではありません";
    }

    /// <summary>ラベルを実デバイスに置き換えた命令。割り付けていないラベルと、FB のインスタンスはそのまま残す。</summary>
    public List<LadderLine> Apply(IEnumerable<LadderLine> lines) => lines.Select(l =>
        l.IsPointer || l.IsFbParam || l.IsStatement ? l
        : l with { Args = l.Args.Select((a, i) => l.IsFbCall && i == 0 ? a : _devices.GetValueOrDefault(a, a)).ToList() }).ToList();

    /// <summary>まだ出力できない理由。なければ空。</summary>
    public string Problem
    {
        get
        {
            var blank = Rows.Where(r => r.Device.Length == 0).Select(r => r.Name).ToList();
            if (blank.Count > 0) return "デバイスを割り付けていないラベルがあります: " + string.Join("、", blank.Take(5)) + (blank.Count > 5 ? $" ほか{blank.Count - 5}件" : "");
            return Rows.FirstOrDefault(r => r.Error.Length > 0) is { } bad ? $"{bad.Name}: {bad.Error}" : "";
        }
    }

    private static void CheckStart(AssignStart s, PlcSeries series)
    {
        (s.Device, s.Error, s.Range, s.Used) = ("", "", "", 0);
        if (string.IsNullOrWhiteSpace(s.Typed)) return;
        s.Error = Check(s.Typed, new(s.Kind, 1), series, out var device) ?? (Device.IsConstant(device) ? "先頭に定数は使えません" : "");
        if (s.Error.Length == 0) s.Device = device;
    }

    /// <summary>1つのラベルの中で、各行を先頭から何点目に置くかと、ラベル全体の点数。</summary>
    private (Dictionary<AssignEntry, int> Places, int Size) Place(LabelDefinition? label, string kind, IEnumerable<AssignEntry> group)
    {
        var places = new Dictionary<AssignEntry, int>();
        if (kind.Length == 0) return (places, 0);
        // 使っていないメンバの分も空ける
        var size = (label is { DataType.Length: > 0 } ? Expand(label.DataType) : null)?.Values
            .Where(l => l.Kind.Name == kind && l.Offset != null).Select(l => l.Offset!.Value + l.Kind.Size).DefaultIfEmpty(0).Max() ?? 0;
        foreach (var r in group)
            if (r.Offset != null)
            {
                places[r] = r.Offset.Value;
                size = Math.Max(size, r.Offset.Value + r.Points); // K4 で後ろまで使う分
            }
            else if (r.Index == int.MaxValue && r.Kind.Size > 0) // 定義がなく、使い方から種類だけがわかるもの
            {
                places[r] = size;
                size += Math.Max(r.Kind.Size, r.Points);
            }
        return (places, size);
    }

    /// <summary>定義から決まる先頭。定数のラベルなら、その値。</summary>
    private static string StartOf(LabelDefinition l)
    {
        if (l.Class.Contains("CONSTANT", StringComparison.OrdinalIgnoreCase) && l.Constant.Trim() is { Length: > 0 } c)
            return Device.IsConstant(c) ? c.ToUpperInvariant() : Device.IsConstant("K" + c) ? "K" + c : Device.IsConstant("E" + c) ? "E" + c : "";
        return l.Device.Trim();
    }

    private static void Assign(AssignEntry r, string auto, string autoStatus, PlcSeries series)
    {
        var typed = r.Typed?.Trim() ?? "";
        (r.Device, r.Error, r.Status, r.IsWarning) = (typed.Length > 0 ? typed : auto, "", "", false);
        if (r.Device.Length == 0) { r.Error = "デバイスを入力してください"; return; }
        r.Error = Check(r.Device, r.Kind, series, out var device) ?? "";
        if (r.Error.Length > 0) return;
        r.Device = device;
        var isAuto = typed.Length == 0 || device == auto;
        if (isAuto && auto.Length > 0) { r.Typed = null; r.Status = autoStatus; }
        else if (auto.Length > 0) (r.Status, r.IsWarning) = ("個別に変更中(空で自動)", true);
        else if (r.Kind.Name.Length == 0) (r.Status, r.IsWarning) = ("データ型がわからないので、種類は確かめていません", true);
    }

    private void WarnOverlaps(IEnumerable<string> used, PlcSeries series)
    {
        var all = Rows.Where(r => r.Error.Length == 0).Select(r => (r.Name, Row: (AssignEntry?)r, Cells: Cells(r.Device, Math.Max(1, Math.Max(r.Kind.Size, r.Points)), series))).ToList();
        all.AddRange(used.Select(d => ($"回路の {d}", (AssignEntry?)null, Cells(d, 1, series))));
        foreach (var (_, row, cells) in all)
            if (row != null && all.FirstOrDefault(o => o.Row != row && !(o.Row != null && o.Row.Root == row.Root && (o.Row.Points > 0 || row.Points > 0)) && o.Cells.Any(c => cells.Any(m => m == c || m.StartsWith(c + ".") || c.StartsWith(m + ".")))) is { Name: not null } other)
                (row.Status, row.IsWarning) = ($"{other.Name} と重なっています", true);
    }

    /// <summary>使うデバイスを1点ずつ並べる。</summary>
    private static List<string> Cells(string text, int size, PlcSeries series)
    {
        if (!Device.TrySplit(text, series, out var pre, out var device, out var post, out _)) return [];
        if (!Device.TryParse(device, series, out var prefix, out _, out var n)) return [device + post.ToUpperInvariant()];
        var count = post.Length > 0 ? 1 : pre.TrimStart('@') is { Length: 2 } k ? (k[1] - '0') * 4 : size;
        return Enumerable.Range(n, count).Select(i => $"{prefix}{i}{post.ToUpperInvariant()}").ToList();
    }

    /// <summary>offset 点だけ後ろのデバイス。D0.F の次は D1.0、K4M0 の次は K4M16。決められなければ空。</summary>
    private static string Next(string device, int offset, PlcSeries series)
    {
        if (offset == 0) return device;
        if (offset < 0 || Device.IsConstant(device) || !Device.TrySplit(device, series, out var pre, out var body, out var post, out var index)) return "";
        try
        {
            if (post.Length == 0) return pre + Device.Add(body, pre.Contains('K') || pre.Contains('k') ? offset * 16 : offset, series) + index;
            var bit = Convert.ToInt32(post[1..], 16) + offset;
            return $"{pre}{Device.Add(body, bit / 16, series)}.{bit % 16:X}{index}";
        }
        catch (LadderFormatException) { return ""; }
    }

    private static readonly HashSet<string> Bits = ["X", "Y", "DX", "DY", "M", "L", "F", "V", "B", "SB", "SM", "S", "FX", "FY",
        "TS", "TC", "STS", "STC", "CS", "CC", "LTS", "LTC", "LSTS", "LSTC", "LCS", "LCC"];
    private static readonly HashSet<string> Words = ["D", "W", "R", "ZR", "SD", "SW", "FD", "RD", "Z", "LZ", "G", "TN", "STN", "CN", "LTN", "LSTN", "LCN"];
    /// <summary>接点と現在値のどちらにも使うもの。</summary>
    private static readonly HashSet<string> Timers = ["T", "ST", "C", "LT", "LST", "LC"];

    /// <summary>データ型に合うデバイスか調べる。問題がなければ null。</summary>
    public static string? Check(string text, DataKind kind, PlcSeries series, out string device)
    {
        device = text.Trim();
        if (Label.IsLabel(device)) return "ラベルではなく、デバイスを入れてください";
        if (Device.FindError(device, series, out var value) is { } error) return error;
        device = device.ToUpperInvariant();
        if (value == ValueKind.Constant) return kind.IsWord || kind.Name.Length == 0 ? null : $"{kind.Name}のラベルに定数は使えません";
        if (!Device.TrySplit(device, series, out var pre, out var body, out var post, out _)) return "デバイスとして読めません";
        var type = Regex.Match(body[(body.LastIndexOf('\\') + 1)..].TrimStart('#'), "^[A-Z]+(?=[0-9A-F]*$)").Value;
        if (Device.TryParse(body, series, out var prefix, out _, out _)) type = prefix;
        else if (type.Length > 1 && !Bits.Contains(type) && !Words.Contains(type)) type = type[..1]; // U0\HG0 など
        bool bit = Bits.Contains(type), word = Words.Contains(type) || body.Contains('\\') && type is "G" or "H", timer = Timers.Contains(type);
        if (!bit && !word && !timer) return "ラベルに割り付けられないデバイスです";
        if (kind.IsBit)
            return post.Length > 0 ? word && pre.Length == 0 ? null : "ビットの指定は、D100.0 のようにワードのデバイスに付けてください"
                : (bit || timer) && pre.Length == 0 ? null : "ビットのラベルなので、M100 や D100.0 のようなビットのデバイスを入れてください";
        if (kind.IsWord)
            return post.Length == 0 && (bit ? pre.StartsWith('K') : pre is "" or "@") ? null : "ワードのラベルなので、D100 や K4M100 のようなワードのデバイスを入れてください";
        if (kind.IsFixed) return type == kind.Name && pre.Length == 0 && post.Length == 0 ? null : $"{kind.Name}0 のように、{kind.Name} のデバイスを入れてください";
        return null;
    }

    /// <summary>その名前のラベルかメンバが、定義にあるか。</summary>
    private bool HasName(string arg, IReadOnlyCollection<LabelDefinition> labels) =>
        Label.TryParse(arg, out var root, out _) && labels.FirstOrDefault(d => d.Name == Label.BaseName(root)) is { } label
        && (arg == root || label.DataType.Length > 0 && Expand(label.DataType)?.ContainsKey(arg[label.Name.Length..]) == true);

    /// <summary>「K4」と M100 から K4M100 を作る。D100.0 のようなビットは、まとめられない。</summary>
    private static string? Gather(AssignEntry row, string digit, string suffix, PlcSeries series) =>
        suffix.Length == 0 && row.Kind.IsBit && Device.TrySplit(row.Device, series, out var pre, out _, out var post, out _) && pre.Length == 0 && post.Length == 0
        && Check(digit + row.Device, DataKind.Word, series, out var device) == null ? device : null;

    /// <summary>割り付けたデバイスに、ビットの指定 (.5) やタイマの接点 (.S) などを付ける。</summary>
    private static string? Join(AssignEntry row, string suffix, PlcSeries series)
    {
        if (suffix.Length == 0) return row.Device;
        if (!Device.TrySplit(row.Device, series, out var pre, out var body, out var post, out var index) || post.Length > 0) return null;
        if (row.Kind.IsFixed)
            return suffix[1..].ToUpperInvariant() is "S" or "C" or "N" && Device.TryParse(body, series, out var prefix, out var digits, out _)
                ? prefix + suffix[1..].ToUpperInvariant() + digits + index : null;
        if (!Label.IsBit(suffix)) return null;
        var bit = Convert.ToInt32(suffix[1..], 16);
        if (pre.StartsWith('K')) return bit < (pre[1] - '0') * 4 ? Device.Add(body, bit, series) + index : null;
        return pre.Length == 0 ? $"{body}.{bit:X}{index}" : null;
    }

    /// <summary>「.Open」「[1].Pos」などの場所を探す。見つからなければ、最後の「.5」や「.S」をビットなどの指定とみなす。</summary>
    private static (Leaf? Leaf, string Suffix) Find(Dictionary<string, Leaf>? leaves, string rest)
    {
        var dot = rest.LastIndexOf('.');
        var last = dot >= 0 && !rest[dot..].Contains('[') ? rest[dot..] : "";
        if (leaves != null)
            foreach (var suffix in last.Length > 0 ? new[] { "", last } : [""])
            {
                var path = rest[..(rest.Length - suffix.Length)];
                if (leaves.TryGetValue(path, out var leaf)) return (leaf, suffix);
                // 番号のない配列は、先頭の要素を指す
                if (leaves.FirstOrDefault(p => p.Key.StartsWith(path + "[") && p.Key.IndexOf(']', path.Length) == p.Key.Length - 1).Value is { } first) return (first, suffix);
                // 番号が数字でない配列など。種類だけはわかる
                var plain = IndexRegex().Replace(path, "");
                if (leaves.FirstOrDefault(p => IndexRegex().Replace(p.Key, "") == plain).Value is { } like) return (like with { Offset = null }, suffix);
            }
        return (null, last.Length > 0 && Label.IsBit(last) ? last : "");
    }

    /// <summary>データ型を、デバイスを割り付ける1つずつの要素に開く。構造体の定義がなければ null。</summary>
    private Dictionary<string, Leaf>? Expand(string dataType)
    {
        if (_expanded.TryGetValue(dataType, out var known)) return known;
        var result = new Dictionary<string, Leaf>();
        var next = new Dictionary<string, int>();
        return _expanded[dataType] = Add("", dataType, "", "", 0) ? result : null;

        bool Add(string path, string type, string structName, string comment, int depth)
        {
            var kind = DataKind.Of(type);
            var definition = kind == null ? structs.FirstOrDefault(s => s.Name == LabelTable.TypeName(type)) : null;
            if (kind == null && definition == null || depth > 8) return false;
            var isText = kind is { Size: 0 };
            var range = isText ? Match.Empty : RangeRegex().Match(type);
            // 2次元以上の配列は並び順を確かめていないので、番号を自動で決めない
            var hasRange = !isText && type.Contains("..");
            int from = 0, to = 0;
            if (range.Success && !(int.TryParse(range.Groups[1].Value, out from) && int.TryParse(range.Groups[2].Value, out to) && to >= from && to - from < MaxElements)) return false;
            for (var i = from; i <= to; i++)
            {
                if (result.Count >= MaxElements) return false;
                var p = range.Success ? $"{path}[{i}]" : path;
                if (kind != null)
                {
                    int? offset = kind.Size == 0 || hasRange && !range.Success || next.GetValueOrDefault(kind.Name) < 0 ? null : next.GetValueOrDefault(kind.Name);
                    result[p] = new(kind, offset, LabelTable.TypeName(type), comment, structName, result.Count);
                    next[kind.Name] = offset == null ? -1 : offset.Value + kind.Size; // 大きさのわからないものより後ろは、決められない
                }
                else
                    foreach (var m in definition!.Members)
                        if (!Add($"{p}.{m.Name}", m.DataType, definition.Name, m.Comment, depth + 1)) return false;
            }
            return true;
        }
    }
}
