namespace LadderTemplates.Core;

/// <summary>表の行の並べ替え。行は、同じ種類の中だけで動かす。</summary>
public static class RowOrder
{
    /// <summary>選んだ行を、まとめて1つ上か下へ動かす。動かせなければ null。</summary>
    public static List<T>? Step<T>(IReadOnlyList<T> rows, IReadOnlyCollection<T> selected, bool up, Func<T, string> group) where T : class
    {
        var list = rows.ToList();
        var moved = false;
        for (var k = 1; k < list.Count; k++)
        {
            var (i, to) = up ? (k, k - 1) : (list.Count - 1 - k, list.Count - k);
            if (!selected.Contains(list[i]) || selected.Contains(list[to]) || group(list[i]) != group(list[to])) continue;
            (list[i], list[to]) = (list[to], list[i]);
            moved = true;
        }
        return moved ? list : null;
    }

    /// <summary>行を target の所へ動かす。下へ動かすときは target の後ろ、上へ動かすときは前に入る。違う種類へは動かさない。</summary>
    public static List<T>? MoveTo<T>(IReadOnlyList<T> rows, IReadOnlyCollection<T> selected, T target, Func<T, string> group) where T : class
    {
        var list = rows.ToList();
        var moving = list.Where(r => selected.Contains(r) && group(r) == group(target)).ToList();
        if (moving.Count == 0 || moving.Contains(target)) return null;
        var after = list.IndexOf(moving[0]) < list.IndexOf(target);
        list.RemoveAll(moving.Contains);
        list.InsertRange(list.IndexOf(target) + (after ? 1 : 0), moving);
        return list;
    }

    /// <summary>並び順での位置。決めていない行は、最後にする。</summary>
    public static int Rank(IReadOnlyList<string> order, string key)
    {
        for (var i = 0; i < order.Count; i++) if (order[i] == key) return i;
        return int.MaxValue;
    }
}
