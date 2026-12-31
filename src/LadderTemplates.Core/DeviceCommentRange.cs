namespace LadderTemplates.Core;

/// <summary>
/// GX Works3 のデバイスコメントの画面に、1回で貼り付けられる範囲。
/// 画面にはコメントの列しか貼り付けられず、上から順に入るので、番号が続くデバイスごとに分ける。
/// 間を空の行で埋めると、そこに前からあるコメントを消すおそれがあるので、埋めない。
/// </summary>
public sealed record DeviceCommentRange(string First, string Last, IReadOnlyList<string> Comments)
{
    public string Title => Comments.Count == 1 ? First : $"{First}～{Last}";
    public string Text => CommentTable.ToExcel(Comments.Select(c => new[] { c }));

    public static List<DeviceCommentRange> Create(IEnumerable<(string Device, string Comment)> items, PlcSeries series)
    {
        var parsed = items.Where(i => i.Comment.Length > 0).Select(i => Device.TryParse(i.Device, series, out var prefix, out _, out var number)
            ? (Prefix: prefix, Number: number, i.Device, i.Comment)
            : (Prefix: i.Device, Number: 0, i.Device, i.Comment)); // D0.5 のようなビットの指定は、1つずつにする
        var result = new List<DeviceCommentRange>();
        foreach (var group in parsed.DistinctBy(p => (p.Prefix, p.Number)).GroupBy(p => p.Prefix))
        {
            var rows = group.OrderBy(p => p.Number).ToList();
            for (int start = 0, i = 1; i <= rows.Count; i++)
            {
                if (i < rows.Count && rows[i].Number == rows[i - 1].Number + 1) continue;
                result.Add(new(rows[start].Device, rows[i - 1].Device, rows[start..i].Select(r => r.Comment).ToList()));
                start = i;
            }
        }
        return result;
    }
}
