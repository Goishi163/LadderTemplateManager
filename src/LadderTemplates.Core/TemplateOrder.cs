namespace LadderTemplates.Core;

/// <summary>
/// 左の一覧で並べ替えた順番。並べ替えていない所は持たず、名前順のままにする。
/// テンプレートのファイルは変えずに済むよう、保存場所の中の別のファイルに書く。
/// </summary>
public sealed class TemplateOrder
{
    public sealed class Group
    {
        /// <summary>中の分類の名前。空なら名前順。</summary>
        public List<string> Categories { get; set; } = [];
        /// <summary>テンプレートの Id。空なら名前順。</summary>
        public List<string> Templates { get; set; } = [];
    }

    /// <summary>分類の書き方 (「搬送/コンベア」) ごとの順番。一番上は空の文字。</summary>
    public Dictionary<string, Group> Groups { get; set; } = [];

    public Group? Find(string path) => Groups.GetValueOrDefault(path);

    public void Set(string path, bool categories, List<string> keys)
    {
        if (!Groups.TryGetValue(path, out var g)) Groups[path] = g = new();
        if (categories) g.Categories = keys; else g.Templates = keys;
        if (g.Categories.Count == 0 && g.Templates.Count == 0) Groups.Remove(path);
    }

    /// <summary>決めた順に並べる。決めた後に増えたものは、元の順のまま最後に付ける。</summary>
    public static List<T> Sort<T>(IEnumerable<T> items, Func<T, string> key, List<string>? order) =>
        order is not { Count: > 0 } ? [.. items] : [.. items.OrderBy(i => order.IndexOf(key(i)) is >= 0 and var n ? n : int.MaxValue)];

    /// <summary>壊れたファイルでも落ちないように、値のないところを除く。</summary>
    internal TemplateOrder Clean()
    {
        var clean = new TemplateOrder();
        foreach (var (path, g) in Groups ?? [])
        {
            clean.Set(path, true, [.. (g?.Categories ?? []).Where(k => k != null).Distinct()]);
            clean.Set(path, false, [.. (g?.Templates ?? []).Where(k => k != null).Distinct()]);
        }
        return clean;
    }

    /// <summary>書き出すテンプレートに関わる順番だけを取り出す。</summary>
    public TemplateOrder For(IReadOnlyCollection<LadderTemplate> templates)
    {
        var result = new TemplateOrder();
        foreach (var (path, (categories, ids)) in Contents(templates))
            if (Find(path) is { } g)
            {
                result.Set(path, true, [.. g.Categories.Where(categories.Contains)]);
                result.Set(path, false, [.. g.Templates.Where(ids.Contains)]);
            }
        return result;
    }

    /// <summary>
    /// 読み込んだファイルの順番を取り入れる。前からあるものの並びを変えないよう、
    /// まだ並べ替えておらず、中がすべてファイルにあるものだけの分類で使う。
    /// </summary>
    /// <param name="ids">ファイルの Id と、いまの Id</param>
    /// <returns>順番が変わったか</returns>
    public bool Merge(TemplateOrder file, IReadOnlyDictionary<string, string> ids, IReadOnlyCollection<LadderTemplate> all)
    {
        var changed = false;
        foreach (var (path, (categories, present)) in Contents(all))
        {
            if (file.Find(path) is not { } g) continue;
            void Use(bool isCategory, List<string>? mine, List<string> order, HashSet<string> now)
            {
                if (mine is { Count: > 0 } || order.Count == 0 || !now.All(order.Contains)) return;
                Set(path, isCategory, [.. order.Where(now.Contains)]);
                changed = true;
            }
            Use(true, Find(path)?.Categories, g.Categories, categories);
            Use(false, Find(path)?.Templates, [.. g.Templates.Select(i => ids.GetValueOrDefault(i, "")).Where(i => i.Length > 0).Distinct()], present);
        }
        return changed;
    }

    /// <summary>分類ごとの、中の分類の名前とテンプレートの Id。</summary>
    private static Dictionary<string, (HashSet<string> Categories, HashSet<string> Templates)> Contents(IEnumerable<LadderTemplate> templates)
    {
        var result = new Dictionary<string, (HashSet<string> Categories, HashSet<string> Templates)>();
        (HashSet<string> Categories, HashSet<string> Templates) At(string path) => result.TryGetValue(path, out var c) ? c : result[path] = ([], []);
        foreach (var t in templates)
        {
            var path = "";
            foreach (var part in LadderTemplate.CategoryPath(t.Category))
            {
                At(path).Categories.Add(part);
                path = path.Length > 0 ? path + "/" + part : part;
            }
            At(path).Templates.Add(t.Id);
        }
        return result;
    }
}
