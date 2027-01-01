using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

public static partial class TemplateEngine
{
    // 変数の書き方は2つ。
    //   {名前} {名前+1}   … デバイス全体が変数。値は「M100」
    //   M(名前) M(名前+1) … 番号だけが変数。値は「100」。1つの番号を M(n) D(n) のように共用できる
    private const string NamePattern = @"[^{}()\s;""+\-,]+";
    private const string OffsetPattern = @"\s*(?<off>[+-]\s*\d{1,6})?\s*";

    [GeneratedRegex(@"\{\s*(?<name>" + NamePattern + ")" + OffsetPattern + @"\}")]
    private static partial Regex BraceRegex();

    // SM400Z(n) のように、番号の変わらない SM と SD の後ろに付くインデックスも変数にできる
    [GeneratedRegex(@"\{\s*(?<name>" + NamePattern + ")" + OffsetPattern + @"\}"
        + @"|(?<=^|[^A-Z0-9_]|(?<![A-Z0-9_])K\d|(?<![A-Z0-9_])(?:K\d)?S[MD]\d+)(?<pre>" + Device.Prefixes + @"|K)\(\s*(?<name>" + NamePattern + ")" + OffsetPattern + @"\)",
        RegexOptions.IgnoreCase)]
    private static partial Regex VariableRegex();

    /// <summary>番号を直接書いた SM と SD。K4SM400 や SD0.5、SD0Z(n) の形も含む。</summary>
    [GeneratedRegex(@"^@?(?:K\d)?(?<key>S[MD]\d+(?:\.[0-9A-F])?)(?:L?Z(?:\d+|\(.*\)))?$", RegexOptions.IgnoreCase)]
    private static partial Regex SpecialRegex();

    [GeneratedRegex("^" + NamePattern + "$")]
    private static partial Regex NameRegex();

    [GeneratedRegex(@"^(LD|LDI|AND|ANI|OR|ORI|(LD|AND|OR)[PF]I?)$")]
    private static partial Regex ContactRegex();

    public static bool IsValidName(string name) => NameRegex().IsMatch(name);

    private static string Name(Match m) => m.Groups["name"].Value;
    private static int Offset(Match m) => m.Groups["off"].Success ? int.Parse(m.Groups["off"].Value.Replace(" ", "")) : 0;
    private static string Code(LadderLine l) => string.Join(' ', l.Args.Prepend(l.Mnemonic));

    /// <summary>
    /// 変数の使われている場所。ステートメントとノートでは {名前} だけを変数とみなす
    /// (「ランプ P(点灯)」のような普通の文を変数にしないため)。
    /// </summary>
    private static IEnumerable<Match> Uses(IEnumerable<LadderLine> lines) =>
        lines.SelectMany(l => VariableRegex().Matches(Code(l)).Concat(BraceRegex().Matches(l.Note)));

    /// <summary>本文に出てくる変数名を、出てくる順に重複なく返す。</summary>
    public static List<string> FindVariables(string body) =>
        Uses(InstructionList.Parse(body)).Select(Name).Distinct().ToList();

    /// <summary>
    /// コメントを付けられるデバイスを、本文に出てくる順に返す。M(n+1) や {起動} のように、変数のままの書き方で返す。
    /// 定数、ネスティング (N)、ユニット番号だけの指定 (U0) は、変数の値を入れてから IsCommentable で除く。
    /// </summary>
    public static List<string> CommentKeys(IEnumerable<LadderLine> lines)
    {
        var keys = new List<string>();
        // {n}.K4Open は、メンバ Open のコメントを使う
        foreach (var arg in lines.SelectMany(l => l.Operands.Where(a => !a.StartsWith('"')).Select(a => Label.RemoveDigit(a, l, out _))))
        {
            if (SpecialRegex().Match(arg) is { Success: true } special) keys.Add(special.Groups["key"].Value.ToUpperInvariant());
            var found = VariableRegex().Matches(arg);
            foreach (Match m in found)
            {
                var pre = m.Groups["pre"].Value.ToUpperInvariant();
                if (pre is "K" or "N") continue;
                // D(n).5 はビットごとにコメントを付けられるので、ワードとは分ける
                var rest = arg[(m.Index + m.Length)..];
                // {n}.Open のような構造体のメンバも、同じように分ける
                var bit = Label.IsBit(rest) ? rest.ToUpperInvariant() : pre.Length == 0 && rest.StartsWith('.') ? rest
                    : rest.Length > 1 && rest[0] == '.' && char.IsAsciiHexDigit(rest[1]) ? rest[..2].ToUpperInvariant() : "";
                keys.Add(KeyOf(m) + bit);
            }
            if (found.Count == 0 && Device.TrySplit(arg, PlcSeries.IqR, out _, out var device, out var post, out var index))
            {
                keys.Add(device + post.ToUpperInvariant());
                if (index.Length > 0) keys.Add(index);
            }
        }
        return keys.Distinct().ToList();
    }

    /// <summary>値を入れた後のデバイスに、コメントを付けられるか。</summary>
    public static bool IsCommentable(string device) =>
        !Device.IsConstant(device) && !Regex.IsMatch(device, @"^(N\d+|U[0-9A-F]+|J\d+)$", RegexOptions.IgnoreCase);

    /// <summary>特殊リレー (SM) か特殊レジスタ (SD) か。番号ごとに役割が決まっているので、番号を変えない。</summary>
    public static bool IsSpecial(string device, PlcSeries series) =>
        Device.TryParse(device, series, out var prefix, out _, out _) && prefix is "SM" or "SD";

    /// <summary>CommentKeys が返した書き方が、番号を直接書いた SM か SD か。</summary>
    public static bool IsSpecialKey(string key) => SpecialRegex().IsMatch(key);

    /// <summary>変数の前に付いている種類。M(n) なら M、{名前} なら空。</summary>
    public static List<string> PrefixesOf(IEnumerable<LadderLine> lines, string name) =>
        Uses(lines).Where(m => Name(m) == name).Select(m => m.Groups["pre"].Value.ToUpperInvariant()).Distinct().ToList();

    /// <summary>本文の書き間違いを探す。</summary>
    public static List<string> FindProblems(string body)
    {
        var problems = new List<string>();
        var lines = InstructionList.Parse(body);
        if (lines.All(l => l.IsStatement)) problems.Add("命令が1つもありません");
        foreach (var line in lines)
        {
            var rest = BraceRegex().Replace(line.ToString(), "");
            string? problem =
                rest.Contains('{') || rest.Contains('}') ? "{ } の書き方が正しくありません"
                : HasBadParenthesis(line) ? "( ) の書き方が正しくありません(例: M(n+1))"
                : line.IsStatement || line.IsPointer || line.IsFbParam ? null
                : line.Mnemonic == "FBCALL" && line.Args.Count != 2 ? "FBCALL には、FBの名前とインスタンス名を書いてください"
                : line.Mnemonic.StartsWith('{') || line.Mnemonic.Any(char.IsAsciiDigit) && Device.TrySplit(line.Mnemonic, PlcSeries.IqR, out _, out _, out _, out _)
                    ? "デバイスの前に命令(LD、OUTなど)がありません"
                : ContactRegex().IsMatch(line.Mnemonic) && line.Args.Count != 1
                    ? $"{line.Mnemonic} のデバイスは1つだけ書いてください" : null;
            if (problem != null) problems.Add($"{line.LineNumber}行目: {problem}");
        }
        return problems;
    }

    private static bool HasBadParenthesis(LadderLine line) =>
        !line.IsFbParam && line.Args.Prepend(line.Mnemonic).Where(a => !a.StartsWith('"'))
            .Any(a => VariableRegex().Replace(a, "") is var rest && (rest.Contains('(') || rest.Contains(')')));

    /// <param name="overrides">個別に決めたデバイス。キーは M(n+1) のような書き方。あれば計算した番号より優先する。</param>
    public static string Substitute(string text, IReadOnlyDictionary<string, string> values, PlcSeries series,
        IReadOnlyDictionary<string, string>? overrides = null) =>
        VariableRegex().Replace(text, m =>
            overrides != null && overrides.TryGetValue(KeyOf(m), out var device) ? device
            : values.TryGetValue(Name(m), out var value) && value.Length > 0
                ? Device.Add(m.Groups["pre"].Value.ToUpperInvariant() + value, Offset(m), series) : m.Value);

    /// <summary>変数に値を入れる。値のない変数は {名前} のまま残す。</summary>
    public static List<LadderLine> Apply(IEnumerable<LadderLine> lines, IReadOnlyDictionary<string, string> values,
        PlcSeries series, IReadOnlyDictionary<string, string>? overrides = null) =>
        lines.Select(l => l with
        {
            Mnemonic = Substitute(l.Mnemonic, values, series, overrides),
            Args = l.Args.Select(a => Substitute(a, values, series, overrides)).ToList(),
            Note = Substitute(l.Note, values, series, overrides),
        }).ToList();

    /// <summary>空白や大文字・小文字の違いをそろえた書き方。M(n+1)、{工程+1}。</summary>
    private static string KeyOf(Match m)
    {
        var inner = Name(m) + (Offset(m) == 0 ? "" : Offset(m).ToString("+0;-0"));
        return m.Groups["pre"].Success ? $"{m.Groups["pre"].Value.ToUpperInvariant()}({inner})" : "{" + inner + "}";
    }

    /// <summary>1つの変数から番号が決まるデバイスの書き方を、種類と番号の順に返す。</summary>
    public static List<(string Key, string Prefix, int Offset)> PartsOf(IEnumerable<LadderLine> lines, string name) =>
        Uses(lines).Where(m => Name(m) == name)
            .Select(m => (Key: KeyOf(m), Prefix: m.Groups["pre"].Value.ToUpperInvariant(), Offset: Offset(m))).Distinct()
            .OrderBy(p => p.Prefix, StringComparer.Ordinal).ThenBy(p => p.Offset).ToList();

    /// <summary>
    /// 個別に入力したデバイスを調べる。「510」のように番号だけなら、自動で決まるデバイスと同じ種類にする。
    /// </summary>
    public static string? FindPartError(string text, string auto, PlcSeries series, out string device)
    {
        device = text.Trim().ToUpperInvariant();
        if (Device.IsConstant(auto))
        {
            if (!Device.IsConstant(device)) device = "K" + device;
            return Device.IsConstant(device) ? null : $"「{text}」は定数として読めません";
        }
        if (Device.TryParse(device, series, out _, out _, out _)) return null;
        if (Device.TryParse(auto, series, out var prefix, out _, out _) && Device.TryParse(prefix + device, series, out _, out _, out _))
        {
            device = prefix + device;
            return null;
        }
        return Device.FindError(device, series, out _) ?? $"「{text}」はデバイス番号として読めません";
    }

    public static string Rename(string body, string oldName, string newName) =>
        VariableRegex().Replace(body, m => Name(m) != oldName ? m.Value
            : m.Value[..(m.Groups["name"].Index - m.Index)] + newName + m.Value[(m.Groups["name"].Index - m.Index + oldName.Length)..]);

    private static IEnumerable<string> BaseNames()
    {
        for (var i = 1; ; i++)
            foreach (var c in "nmkjpqrstuvw")
                yield return i == 1 ? c.ToString() : $"{c}{i}";
    }

    /// <summary>これより離れた番号は、別のまとまりとみなす。</summary>
    private const int GroupGap = 16;

    /// <summary>
    /// 命令に直接書かれたデバイスを、すべて変数に置き換える。元の番号は初期値になる。
    /// group が true なら、番号の近いデバイスを M(n) M(n+1) のように1つの先頭番号にまとめる。
    /// X と Y は配線で決まり連番とは限らないので、まとめない。
    /// 特殊リレー/レジスタ (SM/SD) は、番号ごとに役割が決まっているので変数にせず、番号のまま残す。
    /// X(n) のように種類は残し、番号だけを変数にする。U3E0\G100 などは番号だけを取り出せないので、{n} で全体を変数にする。
    /// </summary>
    public static (string Body, List<TemplateVariable> Added) DevicesToVariables(
        string body, PlcSeries series, bool includeConstants, bool group = false)
    {
        var lines = InstructionList.Parse(body);
        var used = FindVariables(body).ToHashSet(); // 元からある同名の変数とは別物なので混ぜない
        var added = new List<TemplateVariable>();
        var map = new Dictionary<string, string>(); // デバイス → 置き換える文字

        // 変数名は n, m, k … の文字にする。元の番号は初期値に残す
        string Single(string value)
        {
            var name = BaseNames().First(used.Add);
            var (pre, number) = SplitPrefix(value, series);
            added.Add(new() { Name = name, Default = number });
            return Wrap(pre, name);
        }
        // ラベルは、構造体のメンバを除いた部分だけを変数にする。Cyl1 を1回変えれば Cyl1.Open も Cyl1.Close も変わる
        bool IsLabel(string arg, out string root, out string member)
        {
            root = member = "";
            return !arg.Contains('{') && !arg.Contains('(') && !arg.StartsWith('"') && Label.TryParse(arg, out root, out member);
        }
        bool Target(string arg, out string pre, out string device, out string post, out string index)
        {
            pre = device = post = index = "";
            return !arg.Contains('{') && !arg.Contains('(') && !arg.StartsWith('"') && !Device.IsConstant(arg)
                && Device.TrySplit(arg, series, out pre, out device, out post, out index);
        }

        var found = lines.SelectMany(l => l.Operands.Select(a => Label.RemoveDigit(a, l, out _)))
            .SelectMany(a => IsLabel(a, out var label, out _) ? [label] : Target(a, out _, out var d, out _, out var z) ? z.Length > 0 ? [d, z] : new[] { d } : []).Distinct()
            .Select((d, order) => { Device.TryParse(d, series, out var p, out var digits, out var n); return (Device: d, Prefix: p, Digits: digits, Number: n, Order: order); })
            .ToList();

        // 近い番号どうしを組にし、本文に出てくる順に変数を作る
        var clusters = new List<List<(string Device, string Prefix, string Digits, int Number, int Order)>>();
        foreach (var d in found.OrderBy(d => d.Prefix, StringComparer.Ordinal).ThenBy(d => d.Number))
        {
            var last = clusters.LastOrDefault();
            if (group && last != null && last[0].Prefix == d.Prefix && d.Prefix is not ("" or "X" or "Y" or "DX" or "DY" or "P" or "I" or "N" or "Z" or "LZ")
                && d.Number - last[^1].Number <= GroupGap) last.Add(d);
            else clusters.Add([d]);
        }
        foreach (var c in clusters.OrderBy(c => c.Min(d => d.Order)))
        {
            if (IsSpecial(c[0].Device, series)) { foreach (var d in c) map[d.Device] = d.Device; continue; }
            if (c.Count == 1) { map[c[0].Device] = Single(c[0].Device); continue; }
            // まとまりごとに n, m, k … と名付ける。飛び離れた番号は別のまとまりなので、別の名前になる
            var name = BaseNames().First(used.Add);
            added.Add(new() { Name = name, Default = c[0].Digits });
            foreach (var d in c)
                map[d.Device] = $"{d.Prefix}({name}{(d.Number == c[0].Number ? "" : "+" + (d.Number - c[0].Number))})";
        }

        string Convert(string arg, LadderLine line)
        {
            if (includeConstants && Device.IsConstant(arg))
            {
                var value = arg.ToUpperInvariant();
                return map.TryGetValue(value, out var known) ? known : map[value] = Single(value);
            }
            // K4Flag は K4{n}、Cyl.K4Open は {n}.K4Open にする
            if (Label.RemoveDigit(arg, line, out var digit) is var plain && digit.Length > 0 && IsLabel(plain, out var label, out var member))
                return arg.StartsWith(digit, StringComparison.OrdinalIgnoreCase) ? digit + map[label] + member : map[label] + arg[label.Length..];
            if (IsLabel(arg, out label, out member)) return map[label] + member;
            return Target(arg, out var pre, out var device, out var post, out var index)
                ? pre + map[device] + post + (index.Length > 0 ? map[index] : "") : arg;
        }
        return (InstructionList.ToText(lines.Select(l => l.IsPointer
            ? l with { Mnemonic = Convert(l.Mnemonic, l) } : l.IsFbParam ? l
            : l with { Args = l.Args.Select((a, i) => l.IsFbCall && i == 0 ? a : Convert(a, l)).ToList() })), added);
    }

    /// <summary>固定のデバイス番号が残っているテンプレートを、すべて変数の形にする。</summary>
    public static void MakeAllVariable(LadderTemplate t, PlcSeries series)
    {
        var (body, added) = DevicesToVariables(t.Body, series, includeConstants: false, group: true);
        if (added.Count > 0)
        {
            t.Body = body;
            t.Variables = [.. t.Variables.Where(v => added.All(a => a.Name != v.Name)), .. added];
        }

        // 以前の版が作った {X0} のような、番号がそのまま名前になっている変数を X(n) の形に直す
        ToLetters(t, series, n => IsDeviceName(n, series));
        FixSpecial(t, series);
        FixDigits(t);
    }

    /// <summary>以前の版で「K4Flag」や「Cyl.K4Open」を名前とみなして登録したものを、桁の指定に直す。</summary>
    public static void FixDigits(LadderTemplate t)
    {
        var lines = InstructionList.Parse(t.Body);
        foreach (var v in t.Variables.ToList())
        {
            var key = "{" + v.Name + "}";
            var plain = Label.RemoveDigit(v.Default.Trim(), out var digit);
            // 接点に使っているか、その名前の定義があれば、K で始まる名前のラベル
            if (digit.Length == 0 || !v.Default.Trim().StartsWith(digit, StringComparison.OrdinalIgnoreCase) || t.Labels.Any(l => l.Name == Label.BaseName(v.Default.Trim()))
                || lines.Any(l => l.IsBitUse && l.Args[0] == key) || !lines.Any(l => l.Args.Contains(key))) continue;
            var same = t.Variables.FirstOrDefault(o => o != v && o.Default.Trim() == plain);
            var name = same == null ? key : "{" + same.Name + "}";
            t.Body = ReplaceKey(t.Body, key, digit + name);
            if (same == null) { v.Default = plain; continue; }
            t.Variables.Remove(v);
            if (t.Comments.Remove(key, out var comment)) t.Comments.TryAdd(name, comment);
            t.Order.Remove(key);
        }
        var used = CommentKeys(InstructionList.Parse(t.Body)).ToHashSet();
        string Move(string key) => !used.Contains(key) && Label.RemoveDigit(key, out _) is var plain && used.Contains(plain) ? plain : key;
        foreach (var (key, comment) in t.Comments.ToList())
            if (Move(key) is var moved && moved != key)
            {
                t.Comments.Remove(key);
                t.Comments.TryAdd(moved, comment);
            }
        t.Order = t.Order.Select(Move).Distinct().ToList();
    }

    /// <summary>以前の版で SM(n) や SD(n) として登録した変数を、登録したときの番号に戻す。コメントと並び順も移す。</summary>
    public static void FixSpecial(LadderTemplate t, PlcSeries series)
    {
        var lines = InstructionList.Parse(t.Body);
        var map = new Dictionary<string, string>(); // SM(n) → SM400
        var names = new HashSet<string>();
        List<LadderLine>? original = null;
        for (var i = 0; i < lines.Count; i++)
            for (var j = 0; j < lines[i].Args.Count; j++)
                foreach (Match m in VariableRegex().Matches(lines[i].Args[j]))
                {
                    var pre = m.Groups["pre"].Value.ToUpperInvariant();
                    var value = t.Variables.FirstOrDefault(v => v.Name == Name(m))?.Default.Trim() ?? "";
                    var device = "";
                    try { if (value.Length > 0) device = Device.Add(pre + value, Offset(m), series); }
                    catch (LadderFormatException) { }
                    // 初期値を空にしてあるときは、コピーした回路に残っている番号を使う
                    if (device.Length == 0 && pre is "SM" or "SD" && (original ??= OriginalLines(t, lines)).Count > 0)
                        Device.TrySplit(original[i].Args.ElementAtOrDefault(j) ?? "", series, out _, out device, out _, out _);
                    if (!IsSpecial(device, series)) continue;
                    map.TryAdd(KeyOf(m), device.ToUpperInvariant());
                    names.Add(Name(m));
                }
        if (map.Count == 0) return;
        t.Body = VariableRegex().Replace(t.Body, m => map.GetValueOrDefault(KeyOf(m), m.Value));
        string Move(string key) => map.FirstOrDefault(p => key == p.Key || key.StartsWith(p.Key + ".")) is { Key: not null } p ? p.Value + key[p.Key.Length..] : key;
        var comments = new Dictionary<string, string>();
        foreach (var (key, comment) in t.Comments) comments.TryAdd(Move(key), comment);
        t.Comments = comments;
        t.Order = t.Order.Select(Move).Distinct().ToList();
        var used = FindVariables(t.Body);
        t.Variables = t.Variables.Where(v => !names.Contains(v.Name) || used.Contains(v.Name)).ToList();
    }

    /// <summary>コピーした回路の命令を、本文の行に合わせて並べる。合わなければ空。</summary>
    private static List<LadderLine> OriginalLines(LadderTemplate t, List<LadderLine> lines)
    {
        if (t.Clip == null) return [];
        try
        {
            var source = new Queue<LadderLine>(InstructionList.Parse(new ClipLadder(t.Clip).Body).Where(l => !l.IsStatement));
            if (source.Count != lines.Count(l => !l.IsStatement)) return [];
            return lines.Select(l => l.IsStatement ? l : source.Dequeue()).ToList();
        }
        catch (LadderFormatException) { return []; }
    }

    /// <summary>{起動} のような変数を、初期値の種類を使って X(n) の形に直す。コメントも新しい書き方へ移す。</summary>
    public static void ToLetters(LadderTemplate t, PlcSeries series, Func<string, bool> target)
    {
        var used = FindVariables(t.Body).Concat(t.Variables.Select(v => v.Name)).ToHashSet();
        foreach (var old in FindVariables(t.Body).Where(target))
        {
            var v = t.Variables.FirstOrDefault(x => x.Name == old);
            if (v == null) t.Variables.Add(v = new() { Name = old });
            var name = BaseNames().First(used.Add);
            var braces = BraceRegex().Matches(t.Body).Any(m => Name(m) == old);
            var numbers = VariableRegex().Matches(t.Body).Any(m => Name(m) == old && m.Groups["pre"].Success);
            var pre = "";
            // ノートの中や M(X0) のような書き方にも使われていれば、名前だけを変える
            if (braces && !numbers && !InstructionList.Parse(t.Body).Any(l => BraceRegex().Matches(l.Note).Any(m => Name(m) == old)))
            {
                (pre, var number) = SplitPrefix(v.Default.Length > 0 ? v.Default : old, series);
                if (pre.Length > 0) v.Default = number;
            }
            string Convert(string text) => pre.Length == 0 ? Rename(text, old, name) : BraceRegex().Replace(text, m =>
                Name(m) != old ? m.Value : $"{pre}({name}{m.Groups["off"].Value.Replace(" ", "")})");
            t.Body = Convert(t.Body);
            t.Comments = t.Comments.ToDictionary(c => Convert(c.Key), c => c.Value);
            v.Name = name;
        }
    }

    /// <summary>M(n+1) のような書き方の場所だけを、別の文字に置き換える。</summary>
    public static string ReplaceKey(string body, string key, string text) =>
        VariableRegex().Replace(body, m => KeyOf(m) == key ? text : m.Value);

    /// <summary>まだ使われていない変数名を、n, m, k … の順に探す。</summary>
    public static string NewName(IEnumerable<string> used) => BaseNames().First(n => !used.Contains(n));

    private static bool IsDeviceName(string name, PlcSeries series) =>
        name.TrimEnd('_') is var n && (Device.IsConstant(n.Replace('ー', '-').Replace('＋', '+'))
            || n.Any(char.IsAsciiDigit) && Device.TrySplit(n, series, out _, out _, out _, out _));

    private static string Wrap(string prefix, string name) => prefix.Length > 0 ? $"{prefix}({name})" : "{" + name + "}";

    /// <summary>「X1F」を X と 1F に分ける。番号だけを取り出せないものは、種類を空にして全体を返す。</summary>
    public static (string Prefix, string Number) SplitPrefix(string value, PlcSeries series) =>
        Device.TryParse(value, series, out var pre, out var digits, out _) ? (pre, digits)
        : Device.IsConstant(value) && value[0] is 'K' or 'k' ? ("K", value[1..]) : ("", value);
}
