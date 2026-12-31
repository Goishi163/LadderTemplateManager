namespace LadderTemplates.Core;

/// <summary>印刷するとき、ラダー図をページに分ける。長さの単位は図の行。</summary>
public static class LadderPages
{
    /// <summary>1つの欄に入れる範囲。Slot は、最初の欄を 0 とした番号。1ページに1列なら、欄はページと同じ。</summary>
    public sealed record Part(int Slot, double Top, double Bottom);

    /// <summary>
    /// 回路の途中では欄を変えない。1つの回路だけで1つの欄に入らないときは、接点や文字を切らない行の境目で分ける。
    /// </summary>
    /// <param name="room">欄の番号から、使える高さを返す</param>
    public static List<Part> Split(LadderDiagram d, Func<int, double> room)
    {
        const double eps = 1e-6;
        var parts = new List<Part>();
        var (slot, left, used) = (0, room(0), false);
        void Next() => (slot, left, used) = (slot + 1, room(slot + 1), false);
        void Add(double top, double bottom)
        {
            if (parts.Count > 0 && parts[^1].Slot == slot) parts[^1] = parts[^1] with { Bottom = bottom };
            else parts.Add(new(slot, top, bottom));
            left -= bottom - top;
            used = true;
        }

        foreach (var (top, bottom) in d.Circuits)
        {
            if (bottom - top <= left + eps) { Add(top, bottom); continue; }
            if (used || left < room(slot + 1) - eps) Next();
            var from = top;
            while (bottom - from > left + eps)
            {
                var cut = Cuts(d, from, bottom).Where(y => y - from <= left + eps).DefaultIfEmpty(from + left).Max();
                Add(from, cut);
                from = cut;
                Next();
            }
            Add(from, bottom);
        }
        return parts;
    }

    /// <summary>接点、コイル、文字を切らずに分けられる高さ。線とFBの枠は切れてもよい。</summary>
    private static IEnumerable<double> Cuts(LadderDiagram d, double top, double bottom)
    {
        var shapes = d.Shapes.Where(s => s.Kind is not (ShapeKind.Line or ShapeKind.FbBox) && s.Y2 > top && s.Y < bottom).ToList();
        return shapes.Select(s => s.Y).Where(y => y > top + 0.01 && y < bottom).Distinct()
            .Where(y => shapes.All(s => y <= s.Y + 1e-6 || y >= Bottom(s) - 1e-6));
    }

    /// <summary>接点などは、Y2 に関係なく1行を使う。</summary>
    private static double Bottom(Shape s) => s.Kind is ShapeKind.Statement or ShapeKind.Error or ShapeKind.FbInput or ShapeKind.FbOutput ? s.Y2 : s.Y + 1;
}
