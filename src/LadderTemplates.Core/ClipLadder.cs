using System.Text;

namespace LadderTemplates.Core;

/// <summary>クリップボードの1形式。GX Works3 が付けた名前と、そのままの中身。</summary>
public sealed class ClipFormat
{
    public string Name { get; set; } = "";
    public byte[] Data { get; set; } = [];
}

/// <summary>
/// GX Works3 のラダーエディタでコピーした回路。
/// 中身は .NET の BinaryFormatter の形で、2通りある。どちらも GX Works3 1.130 の実物で確かめた。
/// ・CopyPasteBlocks: 回路を丸ごと選んだとき。行間ステートメント、回路、FB のブロックが並ぶ。
/// ・CopyPasteCells: 回路の一部のセルを選んだとき。
/// 文字だけを書き換えて戻すので、線のつながりなどはコピーしたときのまま残る。
/// </summary>
public sealed class ClipLadder
{
    private const string Prefix = "Melco.GXW3.WorkWindow.Program.Ladder.Editor.Controller.CopyPaste.Data.";
    public const string CellsFormat = Prefix + "CopyPasteCells", BlocksFormat = Prefix + "CopyPasteBlocks";
    /// <summary>FB の入出力に直接つないだデバイスやラベル。命令がないので、この名前で並べる。</summary>
    public const string PinValue = "VAR";
    // WinForms がクリップボードに入れたデータの先頭に付く印
    private static readonly byte[] SerializedMark = new Guid("FD9EA796-3B13-4370-A679-56106BB288FB").ToByteArray();

    /// <summary>本文の1行。Nodes の文字を書き換える。Nodes が空なら書き換えられない。</summary>
    private sealed record Slot(LadderLine Original, string Text, List<NrbfDocument.Node> Nodes, NrbfDocument.Node? Note = null)
    {
        public string Code => (Original with { Note = "" }).ToString();
    }
    private sealed record Cell(int Column, int Row, string Text, int Slot, bool IsLine, bool IsOutput, int Span = 1);
    /// <summary>セルの並び。VLines は、そのセルの左端から、1つ上の行までの縦線。</summary>
    private sealed record CellGrid(List<Cell> Cells, List<(int Column, int Row)> VLines);

    private abstract class Block { public int Start, Count; }
    private sealed class StatementBlock : Block { public NrbfDocument.Obj Obj = null!; public NrbfDocument.Node? Node; public string Text = ""; public List<string> Lines = []; public object? Item; }
    private sealed class CircuitBlock : Block { public CellGrid Grid = null!; }
    private sealed class FbBlock : Block { public List<(string Name, CellGrid? Grid)> Inputs = [], Outputs = []; }
    private sealed class OtherBlock : Block;

    private readonly List<ClipFormat> _formats;
    private readonly NrbfDocument _doc;
    private readonly bool _marked;
    private readonly string _format;
    private readonly List<Slot> _slots = [];
    private readonly List<Block> _blocks = [];
    private readonly List<string> _fixed = [];
    private readonly List<(NrbfDocument.Node Node, string Text)> _keep = []; // 書き換えない文字 (FB の名前など)
    private readonly List<HashSet<NrbfDocument.Text>> _commentKeys = [];
    private readonly List<(string Device, NrbfDocument.Node Node, string Text)> _comments = [];

    /// <summary>一緒にコピーされたコメント。構造体のメンバは、構造体のコメントとメンバのコメントに分ける。</summary>
    public IEnumerable<(string Device, string Comment)> Comments => _comments.Select(c => (Device: Plain(c.Device), c.Text)).SelectMany(c => MemberRoot(c.Device) is { } root && SplitMember(c.Text) is var (parent, member)
        ? parent.Length > 0 ? new[] { (root, parent), (c.Device, member) } : [(c.Device, member)]
        : [(c.Device, CommentTable.Clean(c.Text))]).DistinctBy(c => c.Item1);

    /// <summary>「Cyl1.K4Open」を「Cyl1.Open」にする。接点に使っている名前は、桁の指定ではない。</summary>
    private string Plain(string name) =>
        _slots.Any(s => s.Original.IsBitUse && s.Original.Args[0] == name) ? name : Label.RemoveDigit(name, out _);

    /// <summary>「Cyl1.Open」なら「Cyl1」。メンバの中のメンバは実物で確かめていないので、分けない。</summary>
    private static string? MemberRoot(string label) =>
        Label.TryParse(label, out var root, out var member) && member.Length > 0 && !Label.IsBit(member) && member.LastIndexOf('.') == 0 ? root : null;

    /// <summary>構造体のメンバのコメントは「構造体のコメント.メンバのコメント」になっている。どちらも空なら「.」だけになる。</summary>
    private static (string Parent, string Member) SplitMember(string text)
    {
        var i = text.IndexOf('.');
        return i < 0 ? ("", CommentTable.Clean(text)) : (CommentTable.Clean(text[..i]), CommentTable.Clean(text[(i + 1)..]));
    }

    /// <summary>行間ステートメントを足せるか。回路の一部だけをコピーしたデータには、入れる場所がない。</summary>
    public bool HasStatements => _format == BlocksFormat;

    public ClipLadder(List<ClipFormat> formats)
    {
        _formats = formats;
        var found = formats.FirstOrDefault(f => f.Name == BlocksFormat) ?? formats.FirstOrDefault(f => f.Name == CellsFormat)
            ?? throw new LadderFormatException("GX Works3のラダーがコピーされていません。ラダーエディタで回路を選び、Ctrl+Cを押してからもう一度試してください。");
        _format = found.Name;
        var data = found.Data;
        _marked = data.AsSpan().StartsWith(SerializedMark);
        try { _doc = new(_marked ? data[SerializedMark.Length..] : data); }
        catch (FormatException e) { throw new LadderFormatException("コピーした回路を読めませんでした: " + e.Message); }

        if (HasStatements) ReadBlocks();
        else ReadCells();
        if (_slots.All(l => l.Nodes.Count == 0)) throw new LadderFormatException("コピーした範囲に命令がありません。");
        ReadComments("CommentList");
        ReadComments("DeviceCommentList");
    }

    private object? Get(object? obj, string property) => _doc.Get(obj, $"<{property}>k__BackingField");
    /// <summary>文字の入っている場所。文字でなければ null。</summary>
    private NrbfDocument.Node? NodeOf(object? obj, string property) =>
        (obj as NrbfDocument.Obj)?.Members.GetValueOrDefault($"<{property}>k__BackingField") is NrbfDocument.Node n && _doc.Resolve(n) is NrbfDocument.Text ? n : null;
    private string TextOf(object? node) => (_doc.Resolve(node) as NrbfDocument.Text)?.Value ?? "";
    /// <summary>List の中身。使っていない後ろの null は除く。</summary>
    private List<object?> Items(object? list) => _doc.Get(list, "_items") is object?[] items
        ? items.Take(_doc.Get(list, "_size") is int n && n >= 0 ? n : items.Length).ToList() : [];
    private static string ShortName(string className) => className.Split('.', '+')[^1].Replace("CopyPaste", "").Replace("Block", "").Replace("Cell", "");

    private void ReadBlocks()
    {
        foreach (var item in Items(Get(_doc.Root, "CopyPasteBlockList")))
        {
            if (_doc.Resolve(item) is not NrbfDocument.Obj obj) continue;
            var start = _slots.Count;
            Block block;
            if (obj.ClassName.EndsWith(".CopyPasteStatementBlock"))
            {
                var node = NodeOf(obj, "Statement");
                block = new StatementBlock { Obj = obj, Node = node, Text = TextOf(node), Item = item, Lines = SplitStatement(TextOf(node)) };
            }
            else if (Get(obj, "CopyPasteCells") is NrbfDocument.Grid cells)
            {
                block = new CircuitBlock { Grid = ReadGrid(cells, Get(obj, "Connected") as NrbfDocument.Grid) };
            }
            else if (obj.ClassName.EndsWith(".CopyPasteFBBlock") && NodeOf(obj, "InstanceName") is { } instance) block = ReadFb(obj, instance);
            else
            {
                block = new OtherBlock();
                _fixed.Add(ShortName(obj.ClassName));
            }
            // 書き換えられる所のないブロックも、本文に1行置いて、前後のステートメントの場所を決められるようにする
            if (block is not StatementBlock && _slots.Count == start) _slots.Add(new(new(0, $"({ShortName(obj.ClassName)})", [], ""), "", []));
            (block.Start, block.Count) = (start, _slots.Count - start);
            _blocks.Add(block);
        }
        if (_blocks.Count == 0) throw new LadderFormatException("コピーした回路を読めませんでした: 回路の一覧がありません");
    }

    private void ReadCells()
    {
        if (_doc.Get(Get(_doc.Root, "LadderViewCellList"), "_items") is not object?[] rows)
            throw new LadderFormatException("コピーした回路を読めませんでした: 回路の一覧がありません");
        var cells = new List<Cell>();
        var y = 0;
        foreach (var row in rows.Select(_doc.Resolve).OfType<object?[]>())
        {
            for (var x = 0; x < row.Length; x++) AddCell(cells, x, y, row[x]);
            y++;
        }
        _blocks.Add(new CircuitBlock { Grid = new(cells, []), Count = _slots.Count });
    }

    private CellGrid ReadGrid(NrbfDocument.Grid grid, NrbfDocument.Grid? connected)
    {
        int columns = grid.Lengths[0], rows = grid.Lengths[1];
        var cells = new List<Cell>();
        var lines = new List<(int, int)>();
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < columns; x++)
            {
                AddCell(cells, x, y, grid.Items[x * rows + y]);
                if (connected?.Lengths.SequenceEqual(grid.Lengths) == true && connected.Items[x * rows + y] is true) lines.Add((x, y));
            }
        return new(cells, lines);
    }

    private void AddCell(List<Cell> cells, int x, int y, object? item)
    {
        if (_doc.Resolve(item) is not NrbfDocument.Obj cell) return;
        var node = NodeOf(cell, "Instruction");
        var text = TextOf(node);
        var line = Normalize(text);
        if (line == null && NodeOf(cell, "Variable") is { } variable && TextOf(variable) is { Length: > 0 } name)
            (node, text, line) = (variable, name, new(0, PinValue, [name], ""));
        var isLine = cell.ClassName.Contains("HLine");
        if (line == null || node == null)
        {
            if (cell.ClassName.Contains("FB") || cell.ClassName.Contains("Function") || cell.ClassName.Contains("InlineST", StringComparison.OrdinalIgnoreCase))
                _fixed.Add(ShortName(cell.ClassName));
            cells.Add(new(x, y, text, -1, isLine, false));
            return;
        }
        var note = NodeOf(Get(cell, "NoteCellCopyPasteCell"), "Comment");
        cells.Add(new(x, y, text, _slots.Count, false, Get(cell, "IsCoil") is true || line.Mnemonic != PinValue && !line.IsPointer && !LadderDiagram.IsContact(line.Mnemonic),
            // 引数のある命令や比較接点は、命令と引数で1列ずつ使う (MOV D0 D10 は3列)
            cell.ClassName.EndsWith(".CommandCellCopyPasteCell") ? 1 + line.Args.Count : 1));
        _slots.Add(new(line with { Note = OneLine(TextOf(note)) }, text, [node], note));
    }

    private FbBlock ReadFb(NrbfDocument.Obj obj, NrbfDocument.Node instance)
    {
        var fb = new FbBlock();
        void Keep(object? value)
        {
            if (value is NrbfDocument.Node n && _doc.Resolve(n) is NrbfDocument.Text t) _keep.Add((n, t.Value));
        }
        Keep(NodeOf(obj, "DefineName"));
        var nodes = new List<NrbfDocument.Node> { instance };
        if (NodeOf(Get(obj, "InstanceCell"), "Variable") is { } cell && TextOf(cell) == TextOf(instance)) nodes.Add(cell);
        _slots.Add(new(new(0, "FBCALL", [TextOf(NodeOf(obj, "DefineName")), TextOf(instance)], ""), TextOf(instance), nodes));

        List<object?> inputs = Items(Get(obj, "InNameList")), outputs = Items(Get(obj, "OutNameList"));
        foreach (var (names, kind) in new[] { (inputs, "IN:"), (outputs, "OUT:") })
            foreach (var n in names)
            {
                Keep(n);
                _slots.Add(new(new(0, TextOf(n), [kind], ""), "", []));
            }
        // 入出力につないだ回路。1つの端子に、セルの並びが1つある
        List<(string, CellGrid?)> Pins(List<object?> names, string property)
        {
            var grids = Items(Get(obj, property));
            return Enumerable.Range(0, Math.Max(names.Count, grids.Count)).Select(i => (i < names.Count ? TextOf(names[i]) : "",
                i < grids.Count && _doc.Resolve(grids[i]) is NrbfDocument.Grid g ? Shorten(ReadGrid(g, null)) : null)).ToList();
        }
        fb.Inputs = Pins(inputs, "InputCellsList");
        fb.Outputs = Pins(outputs, "OutputCellsList");
        return fb;
    }

    /// <summary>FB の箱までを埋めている横線を除く。図が横に広がりすぎるため。</summary>
    private static CellGrid Shorten(CellGrid g)
    {
        if (g.Cells.Any(c => c.Row > 0) || g.VLines.Count > 0) return g;
        var last = g.Cells.Where(c => !c.IsLine).Select(c => c.Column).DefaultIfEmpty(0).Max();
        return g with { Cells = g.Cells.Where(c => c.Column <= last).ToList() };
    }

    /// <summary>コメントの一覧。値は、文字か、文字の List (コメントを複数持てるとき)。</summary>
    private void ReadComments(string property)
    {
        if (_doc.Get(Get(_doc.Root, property), "KeyValuePairs") is not object?[] pairs) return;
        var keys = new HashSet<NrbfDocument.Text>();
        _commentKeys.Add(keys);
        foreach (var pair in pairs.Select(_doc.Resolve).OfType<NrbfDocument.Obj>())
        {
            if (_doc.Get(pair, "key") is not NrbfDocument.Text key) continue;
            keys.Add(key);
            var value = pair.Members.GetValueOrDefault("value");
            if (_doc.Resolve(value) is not NrbfDocument.Text) value = Items(_doc.Resolve(value)).FirstOrDefault(i => TextOf(i).Length > 0);
            if (value is NrbfDocument.Node node && _doc.Resolve(node) is NrbfDocument.Text text) _comments.Add((key.Value, node, text.Value));
        }
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Trim();
    private static List<string> SplitStatement(string text) => text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).ToList();

    /// <summary>FB の定義やインライン ST のように、書き換えられない部品の種類。コピーしたときのまま貼り付けることになる。</summary>
    public List<string> FixedParts => _fixed.Distinct().ToList();

    /// <summary>1つの命令として書き換えられる文字なら、分けた形を返す。</summary>
    private static LadderLine? Normalize(string text)
    {
        var lines = InstructionList.Parse(text);
        return lines is [{ IsStatement: false }] && lines[0].Note.Length == 0
            && InstructionList.Tokenize(text).SequenceEqual(lines[0].Args.Prepend(lines[0].Mnemonic)) ? lines[0] : null;
    }

    /// <summary>命令の一覧。回路の順、その中は左上のセルから右、下の順。</summary>
    public string Body => InstructionList.ToText(OriginalLines);

    private List<LadderLine> OriginalLines => _blocks.SelectMany(b => b is StatementBlock s
        ? s.Lines.Select(l => new LadderLine(0, "", [], l)) : _slots.Skip(b.Start).Take(b.Count).Select(x => x.Original)).ToList();

    /// <summary>本文がこの回路に戻せる形か調べる。命令の種類と数は変えられない。</summary>
    public string? FindMismatch(IReadOnlyList<LadderLine> lines)
    {
        var codes = lines.Where(l => !l.IsStatement).ToList();
        if (codes.Count != _slots.Count) return $"GX Works3から取り込んだ回路は、命令の数を変えられません(元は{_slots.Count}行)";
        for (var i = 0; i < codes.Count; i++)
        {
            var original = _slots[i].Original;
            var samePointer = original.IsPointer && codes[i].IsPointer && original.Mnemonic[0] == codes[i].Mnemonic[0];
            if (original.Mnemonic != codes[i].Mnemonic && !samePointer || original.Args.Count != codes[i].Args.Count
                || original.IsFbCall && original.Args[0] != codes[i].Args[0] || original.IsFbParam && original.Args[0] != codes[i].Args[0])
                return $"{codes[i].LineNumber}行目: GX Works3から取り込んだ回路は、デバイス以外を変えられません(元は {original})";
            if (_slots[i].Note == null && codes[i].Note.Length > 0)
                return $"{codes[i].LineNumber}行目: この命令には、ノートを付けられません";
        }
        var starts = _blocks.Where(b => b is not StatementBlock).Select(b => b.Start).Append(_slots.Count).ToHashSet();
        var count = 0;
        foreach (var l in lines)
            if (!l.IsStatement) count++;
            else if (!HasStatements) return "回路の一部だけをコピーしたデータには、ステートメントを入れられません。回路を丸ごと選んでコピーしてください";
            else if (!starts.Contains(count)) return $"{l.LineNumber}行目: ステートメントは、回路と回路の間にだけ入れられます";
        return null;
    }

    /// <summary>回路ごとに分ける。本文が合っていないときは null。</summary>
    public List<Circuit>? Split(IReadOnlyList<LadderLine> lines)
    {
        if (FindMismatch(lines) != null) return null;
        var result = new List<Circuit>();
        var i = 0;
        List<string> Statements()
        {
            var s = new List<string>();
            while (i < lines.Count && lines[i].IsStatement) s.Add(lines[i++].Note);
            return s;
        }
        foreach (var b in _blocks.Where(b => b is not StatementBlock))
        {
            var statements = Statements();
            result.Add(new(statements, lines.Skip(i).Take(b.Count).ToList()));
            i += b.Count;
        }
        if (Statements() is { Count: > 0 } last) result.Add(new(last, []));
        return result;
    }

    /// <summary>命令を差し替えた、貼り付け用のデータを作る。</summary>
    /// <param name="comments">差し替えた後のデバイスのコメント。貼り付けたときに GX Works3 へ登録される。null なら、元のデータのコメントの番号だけを直す。</param>
    public List<ClipFormat> Build(IReadOnlyList<LadderLine> lines, PlcSeries series, IReadOnlyDictionary<string, string>? comments = null)
    {
        if (FindMismatch(lines) is { } error) throw new LadderFormatException(error);
        var circuits = Split(lines)!;
        lines = lines.Where(l => !l.IsStatement).ToList();
        var edits = new List<(NrbfDocument.Node, byte[])>();
        var nextId = _doc.NextId;

        // 回路の中で、どのデバイスがどれに変わったか。コメントなど命令以外の文字に使う
        var devices = new Dictionary<string, string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var original = _slots[i].Original;
            foreach (var (from, to) in original.Args.Zip(lines[i].Args))
                if (Device.TrySplit(from, series, out _, out var a, out _, out var az) && Device.TrySplit(to, series, out _, out var b, out _, out var bz))
                {
                    devices.TryAdd(Key(a, series), b);
                    if (az.Length > 0 && bz.Length > 0) devices.TryAdd(Key(az, series), bz);
                }
                else if (from != to && Label.TryParse(from, out var root, out _))
                {
                    devices.TryAdd(from, to);
                    if (Label.TryParse(to, out var newRoot, out _)) devices.TryAdd(root, newRoot);
                    // Cyl1.K4Open が変われば、Cyl1.Open という見出しのコメントも変える
                    if (Label.RemoveDigit(from, original, out var digit) is var plain && digit.Length > 0)
                    {
                        var target = Device.TrySplit(to, series, out _, out var body, out _, out _) ? body : Label.RemoveDigit(to, original, out _);
                        devices.TryAdd(plain, target);
                        if (Label.TryParse(plain, out root, out _) && Label.TryParse(target, out newRoot, out _)) devices.TryAdd(root, newRoot);
                    }
                }
        }

        // 1. 命令以外の文字列のうち、デバイス名そのものを直す
        var newValue = new Dictionary<int, string>(); // 文字列の番号 → 書き換え後の値
        var fixedTexts = _slots.SelectMany(l => l.Nodes.Append(l.Note)).Concat(_keep.Select(k => k.Node)).Concat(_blocks.OfType<StatementBlock>().Select(b => b.Node))
            .OfType<NrbfDocument.Text>().ToHashSet();
        foreach (var t in _doc.Texts)
        {
            newValue[t.Id] = t.Value;
            if (!fixedTexts.Contains(t) && devices.TryGetValue(Key(t.Value, series), out var to)) newValue[t.Id] = to;
        }
        // コメントの見出しが重なると貼り付け側で読めなくなるため、重なる分は元の名前に戻す
        foreach (var keys in _commentKeys)
        {
            var taken = new HashSet<string>();
            foreach (var k in keys.Where(k => !taken.Add(newValue[k.Id])).ToList())
            {
                newValue[k.Id] = k.Value;
                if (!taken.Add(k.Value))
                    throw new LadderFormatException($"デバイスコメントが {k.Value} で重なるため作れません。別の番号にしてください。");
            }
        }

        // 2. 命令。同じ文字列を複数のセルが共有していることがあるので、値が分かれるときは別の文字列にする
        var slots = _keep.Select(k => (k.Node, Value: k.Text)).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var slot = _slots[i];
            var code = (lines[i] with { Note = "" }).ToString();
            var value = code == slot.Code ? slot.Text : slot.Original.IsFbCall || slot.Original.Mnemonic == PinValue ? lines[i].Args[^1] : code;
            slots.AddRange(slot.Nodes.Select(n => (n, value)));
            if (slot.Note is { } note) slots.Add((note, lines[i].Note == slot.Original.Note ? TextOf(note) : lines[i].Note));
        }
        slots.AddRange(EditStatements(circuits, edits, ref nextId));
        if (comments != null) EditDeviceComments(comments, devices, series, edits, ref nextId);
        foreach (var c in _comments)
        {
            var name = Plain(c.Device);
            var device = devices.GetValueOrDefault(Key(name, series), name);
            string? Find(string key) => comments?.FirstOrDefault(p => Key(p.Key, series) == Key(key, series)).Value;
            var value = c.Text;
            if (MemberRoot(name) is { } root)
            {
                var (parent, member) = SplitMember(c.Text);
                var now = Find(device) ?? member;
                // 実デバイスにしたときは、構造体のコメントを付けない
                if (MemberRoot(device) is not { } newRoot) value = now;
                else if ((Find(newRoot) ?? parent, now) is var next && next != (parent, member))
                    value = next.Item1 + "." + next.now;
            }
            else if (Find(device) is { } found && found != CommentTable.Clean(c.Text)) value = found;
            slots.Add((c.Node, value));
        }
        foreach (var (node, value) in slots)
            if (node is NrbfDocument.Text t) newValue[t.Id] = value;
        foreach (var (node, value) in slots)
            if (node is NrbfDocument.Ref r && newValue[r.Id] != value)
                edits.Add((r, NrbfDocument.TextRecord(nextId++, value)));

        edits.AddRange(_doc.Texts.Where(t => newValue[t.Id] != t.Value)
            .Select(t => ((NrbfDocument.Node)t, NrbfDocument.TextRecord(t.Id, newValue[t.Id]))));
        var data = _doc.Rewrite(edits);
        return _formats.Select(f => f.Name != _format ? f
            : new ClipFormat { Name = f.Name, Data = _marked ? [.. SerializedMark, .. data] : data }).ToList();
    }

    /// <summary>貼り付けたときに登録されるデバイスコメントを入れ替える。前の一覧は、どこからも参照されなくなる。</summary>
    private void EditDeviceComments(IReadOnlyDictionary<string, string> comments, Dictionary<string, string> devices, PlcSeries series,
        List<(NrbfDocument.Node, byte[])> edits, ref int nextId)
    {
        const string name = "<DeviceCommentList>k__BackingField";
        if (_doc.Root is not NrbfDocument.Obj root || !root.Members.TryGetValue(name, out var old) || old is not (null or NrbfDocument.Ref)) return;
        var original = new Dictionary<string, List<string>>(); // 差し替えた後のデバイス → 元のコメント
        if (_doc.Get(_doc.Resolve(old), "KeyValuePairs") is object?[] pairs)
            foreach (var pair in pairs.Select(_doc.Resolve).OfType<NrbfDocument.Obj>())
            {
                var device = TextOf(pair.Members.GetValueOrDefault("key"));
                original.TryAdd(Key(devices.GetValueOrDefault(Key(device, series), device), series), Items(_doc.Get(pair, "value")).Select(TextOf).ToList());
            }
        // 空のコメントは渡さない。貼り付け先にあるコメントを消さないため
        var items = comments.Where(c => c.Value.Length > 0)
            .Select(c => (Device: ClipDeviceComments.NameOf(c.Key, series), Original: original.GetValueOrDefault(Key(c.Key, series)), c.Value))
            .Where(c => c.Device != null).DistinctBy(c => c.Device)
            .Select(c => (c.Device!, ClipDeviceComments.Replace(c.Original, c.Value))).ToList();
        if (items.Count == 0 && original.Count == 0) return;

        var added = new MemoryStream();
        var id = ClipDeviceComments.Write(new BinaryWriter(added, new UTF8Encoding(false)), items, ref nextId);
        var at = root.Positions[name];
        edits.Add((new NrbfDocument.Span { Start = at, End = at + (old == null ? 1 : 5) }, [9, .. BitConverter.GetBytes(id)]));
        edits.Add((new NrbfDocument.Span { Start = _doc.EndAt, End = _doc.EndAt }, added.ToArray()));
    }

    /// <summary>X0 と X000 のような書き方の違いをそろえる。</summary>
    private static string Key(string text, PlcSeries series) =>
        Device.TryParse(text, series, out var prefix, out _, out var n) ? prefix + n : text;

    /// <summary>行間ステートメントを直す。数が変わったときは、ブロックを足すか、一覧から外す。</summary>
    private List<(NrbfDocument.Node, string)> EditStatements(List<Circuit> circuits, List<(NrbfDocument.Node, byte[])> edits, ref int nextId)
    {
        var texts = new List<(NrbfDocument.Node, string)>();
        if (!HasStatements) return texts;
        var list = Get(_doc.Root, "CopyPasteBlockList");
        var items = Items(list);
        var order = new List<int>(); // 新しい並び。オブジェクトの番号
        var added = new MemoryStream();
        var writer = new BinaryWriter(added, new UTF8Encoding(false));
        var changed = false;
        var classId = _blocks.OfType<StatementBlock>().FirstOrDefault()?.Obj.ClassId ?? 0;
        int IdOf(Block b) => items[_blocks.IndexOf(b)] is NrbfDocument.Ref r ? r.Id : throw new LadderFormatException("この回路では、ステートメントの数を変えられません。");

        var old = new List<StatementBlock>();
        var index = 0;
        foreach (var b in _blocks.Append(null))
        {
            if (b is StatementBlock s) { old.Add(s); continue; }
            var statements = index < circuits.Count ? circuits[index++].Statements : [];
            if (statements.Count == old.Sum(o => o.Lines.Count))
            {
                // 行数が同じなら、改行の入ったステートメントもそのまま使う
                var n = 0;
                foreach (var o in old)
                {
                    var now = statements.Skip(n).Take(o.Lines.Count).ToList();
                    n += o.Lines.Count;
                    if (o.Node != null) texts.Add((o.Node, now.SequenceEqual(o.Lines) ? o.Text : string.Join("\r\n", now)));
                }
                order.AddRange(old.Select(o => _blocks.IndexOf(o)));
            }
            else
            {
                changed = true;
                for (var i = 0; i < statements.Count; i++)
                    if (i < old.Count && old[i].Node is { } node) { texts.Add((node, statements[i])); order.Add(_blocks.IndexOf(old[i])); }
                    else { order.Add(-nextId); classId = WriteStatement(writer, nextId, classId, statements[i]); nextId += 2; }
                // 外すステートメントの文字は、ほかと共有しているかもしれないので変えない
                texts.AddRange(old.Skip(statements.Count).Where(o => o.Node != null).Select(o => (o.Node!, o.Text)));
            }
            old.Clear();
            if (b != null) order.Add(_blocks.IndexOf(b));
        }
        if (!changed) return texts;

        if (_doc.Get(list, "_items") is not object?[] array || !_doc.Arrays.TryGetValue(array, out var span) || list is not NrbfDocument.Obj obj || !obj.Positions.TryGetValue("_size", out var size))
            throw new LadderFormatException("この回路では、ステートメントの数を変えられません。");
        var refs = new MemoryStream();
        var w = new BinaryWriter(refs);
        foreach (var o in order) { w.Write((byte)9); w.Write(o < 0 ? -o : IdOf(_blocks[o])); }
        edits.Add((new NrbfDocument.Span { Start = span.LengthAt, End = span.LengthAt + 4 }, BitConverter.GetBytes(order.Count)));
        edits.Add((new NrbfDocument.Span { Start = span.Start, End = span.End }, refs.ToArray()));
        edits.Add((new NrbfDocument.Span { Start = size, End = size + 4 }, BitConverter.GetBytes(order.Count)));
        edits.Add((new NrbfDocument.Span { Start = _doc.EndAt, End = _doc.EndAt }, added.ToArray()));
        return texts;
    }

    /// <summary>ステートメントのブロックを書く。値は、GX Works3 で普通に入力したステートメントと同じにする。</summary>
    /// <returns>この型の説明を持つオブジェクトの番号</returns>
    private int WriteStatement(BinaryWriter w, int id, int classId, string text)
    {
        if (classId != 0) { w.Write((byte)1); w.Write(id); w.Write(classId); }
        else
        {
            var sample = Items(Get(_doc.Root, "CopyPasteBlockList")).Select(_doc.Resolve).OfType<NrbfDocument.Obj>().First();
            w.Write((byte)5); w.Write(id);
            w.Write(Prefix + "Block.CopyPasteStatementBlock"); w.Write(3);
            w.Write("<Statement>k__BackingField"); w.Write("<StorageType>k__BackingField"); w.Write("CopyPasteBlock+<IsTranslated>k__BackingField");
            w.Write((byte)1); w.Write((byte)0); w.Write((byte)0); // 文字、値、値
            w.Write((byte)8); w.Write((byte)1); // Int32、Boolean
            w.Write(sample.LibraryId);
            classId = id;
        }
        w.Write(NrbfDocument.TextRecord(id + 1, text));
        w.Write(1);
        w.Write(true);
        return classId;
    }

    /// <summary>セルの並びのまま図にする。</summary>
    public LadderDiagram CreateDiagram(IReadOnlyList<LadderLine> raw, IReadOnlyList<LadderLine> resolved, Func<LadderLine, string>? describe = null)
    {
        // 本文が合わないときは、コピーしたときの内容を出す
        if (raw.Count != resolved.Count || FindMismatch(raw) != null) raw = resolved = OriginalLines;
        var circuits = Split(resolved) ?? Split(resolved = raw)!;
        var rawLines = raw.Where(l => !l.IsStatement).ToList();
        var lines = resolved.Where(l => !l.IsStatement).ToList();

        LadderDiagram.Grid Convert(CellGrid g) => new(g.Cells.Where(c => c.Slot >= 0 || c.IsLine || c.Text.Length > 0).Select(c => c.Slot >= 0
            ? new LadderDiagram.GridCell(c.Row, c.Column, lines[c.Slot], rawLines[c.Slot], "", c.IsOutput, c.Span)
            : new LadderDiagram.GridCell(c.Row, c.Column, null, null, c.Text)).ToList(), g.VLines);

        var blocks = _blocks.Where(b => b is not StatementBlock).ToList();
        return LadderDiagram.CreateSections(circuits.Select((c, i) => new LadderDiagram.Section(c.Statements, i >= blocks.Count ? null : blocks[i] switch
        {
            CircuitBlock b => Convert(b.Grid),
            FbBlock b => new LadderDiagram.FbPart(lines[b.Start].Args[0], lines[b.Start].Args[1],
                b.Inputs.Select(p => (p.Name, p.Grid is { } g ? Convert(g) : null)).ToList(), b.Outputs.Select(p => (p.Name, p.Grid is { } g ? Convert(g) : null)).ToList()),
            _ => lines[blocks[i].Start].Mnemonic,
        })), describe);
    }
}
