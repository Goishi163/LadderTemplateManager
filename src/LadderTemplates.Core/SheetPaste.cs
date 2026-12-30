namespace LadderTemplates.Core;

/// <summary>Excel でコピーしたセルを、画面の表のどこに入れるか決める。</summary>
public static class SheetPaste
{
    /// <param name="keys">行ごとの見出し。先頭は書き方 (M(n+1))、続けてデバイス名など。</param>
    /// <param name="headers">「表をコピー」で出す列の名前。0列目が行の見出し。</param>
    /// <param name="readOnly">書き換えられない列。</param>
    /// <returns>変えるセルと、入る場所のなかった行の数。</returns>
    /// <remarks>
    /// 1. 1列目が行の見出しと合えば、行の順番が違っていても見出しの合う行に入れる (「表をコピー」したものを直して戻すとき)。
    /// 2. 右端の列に2列以上を貼り付けたら、1列目をデバイス名とみなして探す (デバイスとコメントの一覧を貼り付けるとき)。
    /// 3. それ以外は Excel と同じく、選んだセルから右下へ順に入れる。
    /// </remarks>
    public static (List<(int Row, int Column, string Text)> Cells, int Skipped) Plan(IReadOnlyList<string[]> keys,
        IReadOnlyList<string> headers, IReadOnlyList<bool> readOnly, int startRow, int startColumn, string text, PlcSeries series)
    {
        var cells = CommentTable.Parse(text);
        var result = new List<(int, int, string)>();
        var skipped = 0;
        // 見出しの行も一緒にコピーしてあれば除く
        if (cells.Count > 0 && cells[0].Count > 0 && cells[0].All(c => c.Trim().Length == 0 || headers.Contains(c.Trim())) && cells[0].Any(c => c.Trim().Length > 0))
            cells.RemoveAt(0);
        var width = cells.Select(r => r.Count).DefaultIfEmpty(0).Max();
        while (startColumn < headers.Count - 1 && readOnly[startColumn]) startColumn++;

        void Put(int row, int column, string value)
        {
            if (column < headers.Count && !readOnly[column]) result.Add((row, column, CommentTable.Clean(value)));
        }
        List<int> Find(string name, bool byDevice)
        {
            name = CommentTable.Normalize(name.Trim(), series);
            return name.Length == 0 ? [] : Enumerable.Range(0, keys.Count)
                .Where(i => keys[i].Skip(byDevice ? 1 : 0).Take(byDevice ? int.MaxValue : 1).Any(k => CommentTable.Normalize(k, series) == name)).ToList();
        }

        var byKey = width >= 2 && cells.Any(r => Find(r[0], false).Count > 0);
        var byDevice = !byKey && width >= 2 && startColumn == headers.Count - 1;
        for (var i = 0; i < cells.Count; i++)
        {
            var row = cells[i];
            if (byKey || byDevice)
            {
                if (row.All(c => c.Trim().Length == 0)) continue;
                var hits = Find(row[0], byDevice);
                if (hits.Count == 0) skipped++;
                foreach (var hit in hits)
                    for (var c = 1; c < row.Count; c++) Put(hit, byKey ? c : startColumn + c - 1, row[c]);
            }
            else if (startRow + i >= keys.Count) skipped++;
            else
                for (var c = 0; c < row.Count; c++) Put(startRow + i, startColumn + c, row[c]);
        }
        return (result, skipped);
    }
}
