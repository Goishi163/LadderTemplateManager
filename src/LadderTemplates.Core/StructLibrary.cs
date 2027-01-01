using System.Text.Json;

namespace LadderTemplates.Core;

/// <summary>同じ名前の構造体の、中身が同じものをまとめた1組。</summary>
public sealed record StructVersion(StructDefinition Definition, List<LadderTemplate> Users);

/// <summary>同じ名前なのに、テンプレートによって中身が違う構造体。</summary>
public sealed record StructConflict(string Name, List<StructVersion> Versions);

/// <summary>
/// 構造体は名前で1つに決まるものとして、すべてのテンプレートで共通に使う。
/// 定義はテンプレートごとのファイルにも同じものを書いておく。ファイルを1つだけ写しても使え、以前の版でも読めるようにするため。
/// </summary>
public static class StructLibrary
{
    /// <summary>中身が同じかを比べるための文字。メンバの順番も、GX Works3 に渡す定義の一部なので比べる。</summary>
    public static string Key(StructDefinition d) => JsonSerializer.Serialize(d);

    /// <summary>使っているテンプレートが多い順に並べる。メンバのない定義は、名前だけを書いたものなので数えない。</summary>
    public static List<StructVersion> Versions(IEnumerable<LadderTemplate> templates, string name) =>
        (from t in templates
         let d = t.Structs.FirstOrDefault(s => s.Name == name && s.Members.Count > 0)
         where d != null
         group (t, d) by Key(d) into g
         orderby g.Count() descending
         select new StructVersion(g.First().d, g.Select(p => p.t).ToList())).ToList();

    /// <summary>中身が分かれている構造体。</summary>
    /// <param name="names">調べる名前。null ならすべて</param>
    public static List<StructConflict> Conflicts(IReadOnlyCollection<LadderTemplate> templates, IEnumerable<string>? names = null) =>
        (names ?? templates.SelectMany(t => t.Structs).Select(s => s.Name)).Distinct()
            .Select(n => new StructConflict(n, Versions(templates, n))).Where(c => c.Versions.Count > 1).OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>登録済みの構造体を、名前ごとに1つずつ。中身が分かれていれば、いちばん多く使われているもの。</summary>
    public static List<StructDefinition> All(IReadOnlyCollection<LadderTemplate> templates) =>
        templates.SelectMany(t => t.Structs).Select(s => s.Name).Distinct().Select(n => Versions(templates, n).FirstOrDefault()?.Definition)
            .OfType<StructDefinition>().OrderBy(d => d.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>構造体と、そのメンバの型になっている構造体を、複製して返す。</summary>
    public static List<StructDefinition> With(IReadOnlyList<StructDefinition> library, string name)
    {
        var result = new List<StructDefinition>();
        void Add(string n)
        {
            if (result.Any(r => r.Name == n) || library.FirstOrDefault(d => d.Name == n) is not { } d) return;
            result.Add(d.Copy());
            foreach (var m in d.Members) Add(LabelTable.TypeName(m.DataType));
        }
        Add(name);
        return result;
    }

    /// <summary>名前だけの構造体と、メンバの型なのに定義が入っていない構造体を、登録済みの定義で埋める。</summary>
    public static void Link(LadderTemplate t, IReadOnlyList<StructDefinition> library)
    {
        for (var i = 0; i < t.Structs.Count; i++)
            if (t.Structs[i].Members.Count == 0 && library.FirstOrDefault(d => d.Name == t.Structs[i].Name) is { } d) t.Structs[i] = d.Copy();
        foreach (var type in t.Structs.SelectMany(s => s.Members).Select(m => LabelTable.TypeName(m.DataType)).Distinct().ToList())
            foreach (var d in With(library, type))
                if (t.Structs.All(s => s.Name != d.Name)) t.Structs.Add(d);
    }

    /// <summary>選んだ定義を、その構造体を使うすべてのテンプレートに入れる。</summary>
    /// <returns>中身の変わったテンプレート</returns>
    public static List<LadderTemplate> Apply(IReadOnlyCollection<LadderTemplate> templates, IReadOnlyCollection<StructDefinition> chosen)
    {
        var changed = new List<LadderTemplate>();
        foreach (var t in templates)
        {
            var old = t.Structs;
            t.Structs = old.Select(s => chosen.FirstOrDefault(c => c.Name == s.Name)?.Copy() ?? s).ToList();
            if (old.Select(Key).SequenceEqual(t.Structs.Select(Key))) continue;
            FollowComments(t, old);
            changed.Add(t);
        }
        var library = chosen.Concat(All(templates).Where(d => chosen.All(c => c.Name != d.Name))).ToList();
        foreach (var t in changed) Link(t, library);
        return changed;
    }

    /// <summary>デバイスの表のコメントのうち、構造体の定義から入ったものを、いまの定義に合わせる。違う文字に書き換えてあるものは変えない。</summary>
    /// <param name="old">変わる前の定義</param>
    public static void FollowComments(LadderTemplate t, IReadOnlyList<StructDefinition> old)
    {
        foreach (var (key, comment) in t.Comments.ToList())
        {
            var before = Find(old);
            if (before is not { Length: > 0 } || before != comment || Find(t.Structs) is not { } now || now == comment) continue;
            if (now.Length > 0) t.Comments[key] = now; else t.Comments.Remove(key);

            string? Find(IReadOnlyList<StructDefinition> structs)
            {
                if (t.Variables.FirstOrDefault(v => key.StartsWith("{" + v.Name + "}.")) is not { } variable) return null;
                var type = t.Labels.FirstOrDefault(l => l.Name == Label.BaseName(variable.Default))?.DataType;
                string? text = null;
                foreach (var part in key[(variable.Name.Length + 3)..].Split('.'))
                {
                    var hasIndex = LabelElements.TrySplit(part, out var name, out var index);
                    var member = structs.FirstOrDefault(s => s.Name == LabelTable.TypeName(type ?? ""))?.Members.FirstOrDefault(m => m.Name == (hasIndex ? name : part));
                    if (member == null) return null;
                    text = hasIndex && member.GetElement(index) is { Length: > 0 } element ? element : member.Comment;
                    type = member.DataType;
                }
                return text;
            }
        }
    }

    /// <summary>a を b に変えるときの違いを、メンバごとに書く。</summary>
    public static string Difference(StructDefinition a, StructDefinition b)
    {
        var parts = new List<string>();
        string Names(IEnumerable<LabelDefinition> l) => string.Join("、", l.Select(m => m.Name));
        var added = b.Members.Where(m => a.Members.All(x => x.Name != m.Name)).ToList();
        var removed = a.Members.Where(m => b.Members.All(x => x.Name != m.Name)).ToList();
        if (added.Count > 0) parts.Add($"増えるメンバ: {Names(added)}");
        if (removed.Count > 0) parts.Add($"なくなるメンバ: {Names(removed)}");
        foreach (var m in b.Members)
        {
            if (a.Members.FirstOrDefault(x => x.Name == m.Name) is not { } o) continue;
            var items = new List<string>();
            void Item(string name, string before, string after) { if (before != after) items.Add($"{name} {Text(before)} → {Text(after)}"); }
            Item("データ型", o.DataType, m.DataType);
            Item("クラス", o.Class, m.Class);
            Item("割付け", o.Device, m.Device);
            Item("初期値", o.Initial, m.Initial);
            Item("定数", o.Constant, m.Constant);
            Item("コメント", o.Comment, m.Comment);
            if (!(o.Elements ?? []).SequenceEqual(m.Elements ?? [])) items.Add("要素のコメント");
            if (items.Count > 0) parts.Add($"{m.Name}: {string.Join("、", items)}");
        }
        if (added.Count == 0 && removed.Count == 0 && !a.Members.Select(m => m.Name).SequenceEqual(b.Members.Select(m => m.Name))) parts.Add("メンバの順番");
        return string.Join("\n", parts);

        static string Text(string s) => s.Length > 0 ? $"「{s}」" : "(空)";
    }
}
