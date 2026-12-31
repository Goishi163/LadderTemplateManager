namespace LadderTemplates.Core;

/// <summary>1つの回路と、その上に付く行間ステートメント。</summary>
public sealed record Circuit(List<string> Statements, List<LadderLine> Lines)
{
    /// <summary>回路ごとに分ける。最後の回路より後ろのステートメントは、命令のない回路として返す。</summary>
    public static List<Circuit> Split(IReadOnlyList<LadderLine> lines)
    {
        var result = new List<Circuit>();
        var statements = new List<string>();
        for (var i = 0; i < lines.Count;)
        {
            // FB の回路ブロックは、入力の回路から出力の回路までで1つの回路
            if (lines[i].IsBlockStart)
            {
                var last = i;
                while (last < lines.Count - 1 && !lines[last].IsBlockEnd) last++;
                result.Add(new(statements, lines.Skip(i).Take(last + 1 - i).ToList()));
                statements = [];
                i = last + 1;
                continue;
            }
            if (lines[i].IsStatement) { statements.Add(lines[i++].Note); continue; }
            var end = LadderDiagram.FindRungEnd(lines, i);
            // ポインタ (P0) は、続く回路の左端に付く
            if (end == i + 1 && lines[i].IsPointer && end < lines.Count && !lines[end].IsStatement) end = LadderDiagram.FindRungEnd(lines, end);
            result.Add(new(statements, lines.Skip(i).Take(end - i).ToList()));
            statements = [];
            i = end;
        }
        if (statements.Count > 0) result.Add(new(statements, []));
        return result;
    }

    /// <summary>1つの回路のステートメントを差し替える。keepBlank なら、入力中の図のために空の行も残す。</summary>
    public static List<LadderLine> SetStatements(IReadOnlyList<LadderLine> lines, int index, IEnumerable<string> statements, bool keepBlank = false) =>
        SetStatements(Split(lines), index, statements, keepBlank);

    public static List<LadderLine> SetStatements(IReadOnlyList<Circuit> source, int index, IEnumerable<string> statements, bool keepBlank = false)
    {
        var circuits = source.ToList();
        if (index < 0 || index >= circuits.Count) return Join(circuits);
        circuits[index] = circuits[index] with { Statements = statements.Select(s => s.Trim()).ToList() };
        return keepBlank ? circuits.SelectMany(c => c.Statements.Select(s => new LadderLine(0, "", [], s)).Concat(c.Lines)).ToList() : Join(circuits);
    }

    /// <summary>ステートメントを差し替えて、1つのプログラムに戻す。空のステートメントは出さない。</summary>
    public static List<LadderLine> Join(IEnumerable<Circuit> circuits) =>
        circuits.SelectMany(c => c.Statements.Where(s => s.Trim().Length > 0).Select(s => new LadderLine(0, "", [], s.Trim())).Concat(c.Lines)).ToList();
}
