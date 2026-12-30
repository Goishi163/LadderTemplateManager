using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

public enum ShapeKind { Line, NormallyOpen, NormallyClosed, Rising, Falling, Compare, Inline, Coil, Box, Statement, Error, FbBox, FbInput, FbOutput }

/// <summary>図形1つ。座標はセル単位で、横線は行の中央 (Y+0.5) を通る。</summary>
public sealed record Shape(ShapeKind Kind, double X, double Y, double X2, double Y2, string Text = "", string SubText = "");

/// <summary>命令リストを回路図の形に並べる。画面表示用のプレビュー。</summary>
public sealed partial class LadderDiagram
{
    public const double OutputWidth = 2.6;
    public double Width { get; private set; }
    public double Height { get; private set; }
    public List<Shape> Shapes { get; } = [];
    /// <summary>回路ごとの上端と下端 (上に付くステートメントを含む)。並びは Circuit.Split と同じ。</summary>
    public List<(double Top, double Bottom)> Circuits { get; } = [];
    public int ErrorCount { get; private set; }

    private abstract record Elem { public abstract double W { get; } public abstract int H { get; } }
    private sealed record Contact(ShapeKind Kind, string Text, string Sub, double Size = 1) : Elem
    {
        public override double W => Size;
        public override int H => 1;
    }
    private sealed record Series(Elem A, Elem B) : Elem
    {
        public override double W => A.W + B.W;
        public override int H => Math.Max(A.H, B.H);
    }
    private sealed record Parallel(Elem A, Elem B) : Elem
    {
        public override double W => Math.Max(A.W, B.W);
        public override int H => A.H + B.H;
    }

    private sealed class Branch(bool isRoot)
    {
        public readonly List<Elem?> Stack = isRoot ? [] : [null];
        public readonly List<object> Children = []; // Branch または Output
        public Elem? Condition => Stack.Count == 0 ? null : Stack[0];
        public double W => (Condition?.W ?? 0) + (Children.OfType<Branch>().Select(b => b.W).DefaultIfEmpty(0).Max());
        public int H => Math.Max(Condition?.H ?? 1, Children.Sum(c => c is Branch b ? b.H : 1));
        public bool IsComplete => Stack.Count <= 1 && Children.Count > 0 && Children.OfType<Branch>().All(b => b.IsComplete);
    }
    private sealed record FbCall(string Type, string Instance, List<string> Inputs, List<string> Outputs);
    private sealed record Output(ShapeKind Kind, string Text, string Sub);

    [GeneratedRegex(@"^(LD|AND|OR)((?:D|E|ED|DT|TM|\$)?(?:<>|>=|<=|=|<|>)(?:_U)?)$")]
    private static partial Regex CompareRegex();

    /// <param name="raw">変数のままの命令 (describe に渡す)</param>
    /// <param name="resolved">値を入れた後の命令。raw と同じ並び。</param>
    /// <param name="describe">デバイスの下に出す文字。なければ何も出さない。</param>
    public static LadderDiagram Create(IReadOnlyList<LadderLine> raw, IReadOnlyList<LadderLine> resolved, Func<LadderLine, string>? describe = null)
    {
        describe ??= _ => "";
        var d = new LadderDiagram();
        var rungs = new List<object>(); // 文字列 (ステートメント)、Branch、命令の並び (図にできない回路)
        var starts = new List<int>(); // rungs の、命令の並びでの位置
        var start = 0;
        while (start < resolved.Count)
        {
            if (resolved[start].IsBlockStart || resolved[start].IsBlockEnd) { start++; continue; }
            starts.Add(start);
            if (resolved[start].IsStatement) { rungs.Add(resolved[start++].Note); continue; }
            var end = FindRungEnd(resolved, start);
            if (resolved[start].IsFbCall)
            {
                var ps = resolved.Skip(start + 1).Take(end - start - 1).ToList();
                rungs.Add(new FbCall(resolved[start].Args[0], string.Join(' ', resolved[start].Args.Skip(1)),
                    ps.Where(p => !p.Args[0].StartsWith("OUT:")).Select(p => p.Mnemonic).ToList(),
                    ps.Where(p => !p.Args[0].StartsWith("IN:")).Select(p => p.Mnemonic).ToList()));
                start = end;
                continue;
            }
            var root = TryBuild(raw, resolved, start, end, describe);
            if (root != null) rungs.Add(root);
            else { d.ErrorCount++; rungs.Add(resolved.Skip(start).Take(end - start).ToList()); }
            start = end;
        }

        d.Width = Math.Max(5, rungs.OfType<Branch>().Select(b => b.W).DefaultIfEmpty(0).Max() + 0.4) + OutputWidth;
        double y = 0;
        var tops = new List<double>();
        foreach (var rung in rungs)
        {
            tops.Add(y);
            switch (rung)
            {
                case string s:
                    d.Shapes.Add(new(ShapeKind.Statement, 0, y, d.Width, y + 0.5, s));
                    y += 0.5;
                    break;
                case Branch b:
                    d.DrawBranch(b, 0, y);
                    d.Rails(y, y + b.H);
                    y += b.H;
                    break;
                case FbCall f:
                    var height = 0.9 + Math.Max(1, Math.Max(f.Inputs.Count, f.Outputs.Count)) * 0.35;
                    double x1 = 1, x2 = Math.Max(4, d.Width - OutputWidth);
                    d.Rails(y, y + height + 0.2);
                    d.Shapes.Add(new(ShapeKind.FbBox, x1, y + 0.1, x2, y + height, f.Type, f.Instance));
                    for (var i = 0; i < f.Inputs.Count; i++) d.Shapes.Add(new(ShapeKind.FbInput, x1, y + 0.75 + i * 0.35, x2, y + 1.1 + i * 0.35, f.Inputs[i]));
                    for (var i = 0; i < f.Outputs.Count; i++) d.Shapes.Add(new(ShapeKind.FbOutput, x1, y + 0.75 + i * 0.35, x2, y + 1.1 + i * 0.35, f.Outputs[i]));
                    y += height + 0.2;
                    break;
                case List<LadderLine> lines:
                    d.Shapes.Add(new(ShapeKind.Error, 0, y, d.Width, y + 1, "図にできない回路: " + string.Join(" / ", lines)));
                    y += 1;
                    break;
            }
        }
        d.Height = y;
        var first = 0;
        foreach (var c in Circuit.Split(resolved))
        {
            var i = starts.FindIndex(s => s >= first);
            if (d.Circuits.Count > 0) d.Circuits[^1] = (d.Circuits[^1].Top, i < 0 ? y : tops[i]);
            d.Circuits.Add((i < 0 ? y : tops[i], y));
            first += c.Statements.Count + c.Lines.Count;
        }
        return d;
    }

    /// <summary>1セル。Line が null なら、Other の文字 (空なら横線) を出す。</summary>
    public sealed record GridCell(int Row, int Column, LadderLine? Line, LadderLine? Raw, string Other);

    /// <summary>GX Works3 のセルの並びをそのまま図にする。</summary>
    public static LadderDiagram CreateGrid(IEnumerable<GridCell> cells, Func<LadderLine, string>? describe = null)
    {
        describe ??= _ => "";
        var list = cells.ToList();
        var d = new LadderDiagram
        {
            Width = list.Count == 0 ? 0 : list.Max(c => c.Column) + 1.5,
            Height = list.Count == 0 ? 0 : list.Max(c => c.Row) + 1,
        };
        foreach (var c in list)
        {
            // 最後の列 (出力) は文字が長いので少し広くする
            double right = c.Column + 1.5 == d.Width ? d.Width : c.Column + 1;
            if (c.Line is not { } line)
            {
                if (c.Other.Length == 0) d.Shapes.Add(new(ShapeKind.Line, c.Column, c.Row + 0.5, right, c.Row + 0.5));
                else d.Shapes.Add(new(ShapeKind.Statement, c.Column, c.Row + 0.25, d.Width, c.Row + 0.75, c.Other));
                continue;
            }
            var args = string.Join(' ', line.Args);
            var (kind, text) = ClassifyContact(line.Mnemonic) is { Kind: not (ShapeKind.Compare or ShapeKind.Inline) } contact
                ? (contact.Kind, args)
                : line.Mnemonic == "OUT" && line.Args.Count == 1 ? (ShapeKind.Coil, args) : (ShapeKind.Box, line.ToString());
            d.Shapes.Add(new(kind, c.Column, c.Row, right, c.Row + 1, text, describe(c.Raw!)));
        }
        if (d.Height > 0) d.Rails(0, d.Height);
        return d;
    }

    private static bool StartsBlock(string op) => op.StartsWith("LD") && ClassifyContact(op) != null;

    internal static int FindRungEnd(IReadOnlyList<LadderLine> lines, int start)
    {
        int depth = 0, i = start;
        if (lines[start].IsFbCall)
        {
            for (i++; i < lines.Count && lines[i].IsFbParam;) i++;
            return i;
        }
        var hasOutput = false;
        for (; i < lines.Count; i++)
        {
            var op = lines[i].Mnemonic;
            if (lines[i].IsStatement || lines[i].IsFbCall) break;
            if (hasOutput && depth == 0 && (StartsBlock(op) || lines[i].IsPointer)) break;
            if (op == "MPS") depth++;
            else if (op == "MPP") depth--;
            else if (op is not ("MRD" or "ANB" or "ORB") && ClassifyContact(op) == null) hasOutput = true;
        }
        return i;
    }

    /// <summary>ビットだけを指定できる接点の命令か。</summary>
    internal static bool IsBitContact(string op) => ClassifyContact(op) is { Kind: not ShapeKind.Compare };

    private static (string Role, ShapeKind Kind)? ClassifyContact(string op)
    {
        switch (op)
        {
            case "LD": case "AND": case "OR": return (op, ShapeKind.NormallyOpen);
            case "LDI": return ("LD", ShapeKind.NormallyClosed);
            case "ANI": return ("AND", ShapeKind.NormallyClosed);
            case "ORI": return ("OR", ShapeKind.NormallyClosed);
            case "LDP": case "ANDP": case "ORP": return (op[..^1], ShapeKind.Rising);
            case "LDF": case "ANDF": case "ORF": return (op[..^1], ShapeKind.Falling);
            case "LDPI": case "ANDPI": case "ORPI": case "LDFI": case "ANDFI": case "ORFI":
                return (op[..^2], ShapeKind.Inline);
            case "INV": case "MEP": case "MEF": case "EGP": case "EGF": return ("AND", ShapeKind.Inline);
        }
        var m = CompareRegex().Match(op);
        return m.Success ? (m.Groups[1].Value, ShapeKind.Compare) : null;
    }

    private static Branch? TryBuild(IReadOnlyList<LadderLine> raw, IReadOnlyList<LadderLine> lines, int start, int end, Func<LadderLine, string> describe)
    {
        var root = new Branch(isRoot: true);
        var cur = root;
        var marks = new Stack<Branch>();

        Branch NewChild(Branch parent)
        {
            var child = new Branch(isRoot: false);
            parent.Children.Add(child);
            return child;
        }

        for (var i = start; i < end; i++)
        {
            var line = lines[i];
            var op = line.Mnemonic;
            switch (op)
            {
                case "ANB" or "ORB":
                    if (cur.Stack.Count < 2 || cur.Children.Count > 0) return null;
                    Elem b = cur.Stack[^1]!;
                    var a = cur.Stack[^2];
                    cur.Stack.RemoveAt(cur.Stack.Count - 1);
                    if (a == null && op == "ORB") return null;
                    cur.Stack[^1] = a == null ? b : op == "ANB" ? new Series(a, b) : new Parallel(a, b);
                    continue;
                case "MPS":
                    if (cur.Stack.Count != 1) return null;
                    marks.Push(cur);
                    cur = NewChild(cur);
                    continue;
                case "MRD" or "MPP":
                    if (marks.Count == 0) return null;
                    cur = NewChild(op == "MRD" ? marks.Peek() : marks.Pop());
                    continue;
            }

            if (ClassifyContact(op) is { } contact)
            {
                var args = string.Join(' ', line.Args);
                var text = contact.Kind switch
                {
                    ShapeKind.Compare => $"{CompareRegex().Match(op).Groups[2].Value} {args}",
                    ShapeKind.Inline => $"{op} {args}".Trim(),
                    _ => args,
                };
                Elem elem = new Contact(contact.Kind, text, describe(raw[i]), contact.Kind == ShapeKind.Compare ? 2 : 1);
                // 出力の後に続く接点は、そこから先の枝になる
                if (cur.Children.Count > 0)
                {
                    if (contact.Role != "AND") return null;
                    cur = NewChild(cur);
                }
                if (contact.Role == "LD") { cur.Stack.Add(elem); continue; }
                if (cur.Stack.Count == 0) return null;
                var top = cur.Stack[^1];
                if (top == null && contact.Role == "OR") return null;
                cur.Stack[^1] = top == null ? elem : contact.Role == "AND" ? new Series(top, elem) : new Parallel(top, elem);
                continue;
            }

            if (cur.Stack.Count > 1) return null;
            var isCoil = op == "OUT" && line.Args.Count == 1;
            cur.Children.Add(new Output(isCoil ? ShapeKind.Coil : ShapeKind.Box,
                isCoil ? line.Args[0] : string.Join(' ', line.Args.Prepend(op)), describe(raw[i])));
        }
        return marks.Count == 0 && root.IsComplete ? root : null;
    }

    private void Wire(double x1, double y1, double x2, double y2)
    {
        if (x1 != x2 || y1 != y2) Shapes.Add(new(ShapeKind.Line, x1, y1 + 0.5, x2, y2 + 0.5));
    }

    private void Rails(double y1, double y2)
    {
        Shapes.Add(new(ShapeKind.Line, 0, y1, 0, y2));
        Shapes.Add(new(ShapeKind.Line, Width, y1, Width, y2));
    }

    private void DrawBranch(Branch b, double x, double y)
    {
        if (b.Condition is { } c) { DrawElem(c, x, y); x += c.W; }
        double row = y, last = y;
        foreach (var child in b.Children)
        {
            last = row;
            if (child is Branch sub) { DrawBranch(sub, x, row); row += sub.H; continue; }
            var o = (Output)child;
            Wire(x, row, Width - OutputWidth, row);
            Shapes.Add(new(o.Kind, Width - OutputWidth, row, Width, row + 1, o.Text, o.Sub));
            row += 1;
        }
        Wire(x, y, x, last);
    }

    private void DrawElem(Elem e, double x, double y)
    {
        switch (e)
        {
            case Contact c:
                Shapes.Add(new(c.Kind, x, y, x + c.W, y + 1, c.Text, c.Sub));
                break;
            case Series s:
                DrawElem(s.A, x, y);
                DrawElem(s.B, x + s.A.W, y);
                break;
            case Parallel p:
                DrawElem(p.A, x, y);
                Wire(x + p.A.W, y, x + p.W, y);
                var y2 = y + p.A.H;
                DrawElem(p.B, x, y2);
                Wire(x + p.B.W, y2, x + p.W, y2);
                Wire(x, y, x, y2);
                Wire(x + p.W, y, x + p.W, y2);
                break;
        }
    }
}
