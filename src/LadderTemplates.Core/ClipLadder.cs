namespace LadderTemplates.Core;

/// <summary>クリップボードの1形式。GX Works3 が付けた名前と、そのままの中身。</summary>
public sealed class ClipFormat
{
    public string Name { get; set; } = "";
    public byte[] Data { get; set; } = [];
}

/// <summary>
/// GX Works3 のラダーエディタでコピーした回路。
/// 中身は .NET の BinaryFormatter の形で、セルごとに「LD X0」のような命令の文字が入っている
/// (PlcMonitor の LadderClip.cs で、GX Works3 1.130 の見本から確かめられた形)。
/// 命令の文字だけを書き換えて戻すので、線のつながりなどはコピーしたときのまま残る。
/// </summary>
public sealed class ClipLadder
{
    public const string CellsFormat = "Melco.GXW3.WorkWindow.Program.Ladder.Editor.Controller.CopyPaste.Data.CopyPasteCells";
    private const string InstructionMember = "<Instruction>k__BackingField";
    // WinForms がクリップボードに入れたデータの先頭に付く印
    private static readonly byte[] SerializedMark = new Guid("FD9EA796-3B13-4370-A679-56106BB288FB").ToByteArray();

    private sealed record Cell(int Row, int Column, string ClassName, string Text, NrbfDocument.Node? Node, bool Editable);

    private readonly List<ClipFormat> _formats;
    private readonly NrbfDocument _doc;
    private readonly bool _marked;
    private readonly List<Cell> _cells = [];
    private readonly List<Cell> _editable;
    private readonly HashSet<NrbfDocument.Text> _commentKeys = [];
    private readonly List<(string Device, NrbfDocument.Node Node, string Text)> _comments = [];

    /// <summary>一緒にコピーされたデバイスコメント。</summary>
    public IEnumerable<(string Device, string Comment)> Comments => _comments.Select(c => (c.Device, CommentTable.Clean(c.Text)));

    public ClipLadder(List<ClipFormat> formats)
    {
        _formats = formats;
        var data = formats.FirstOrDefault(f => f.Name == CellsFormat)?.Data
            ?? throw new LadderFormatException("GX Works3のラダーがコピーされていません。ラダーエディタで回路を選び、Ctrl+Cを押してからもう一度試してください。");
        _marked = data.AsSpan().StartsWith(SerializedMark);
        try { _doc = new(_marked ? data[SerializedMark.Length..] : data); }
        catch (FormatException e) { throw new LadderFormatException("コピーした回路を読めませんでした: " + e.Message); }

        var list = _doc.Get(_doc.Root, "<LadderViewCellList>k__BackingField");
        if (_doc.Get(list, "_items") is not object?[] rows)
            throw new LadderFormatException("コピーした回路を読めませんでした: 回路の一覧がありません");
        var y = 0;
        foreach (var row in rows.Select(_doc.Resolve).OfType<object?[]>())
        {
            for (var x = 0; x < row.Length; x++)
            {
                if (_doc.Resolve(row[x]) is not NrbfDocument.Obj cell) continue;
                var node = cell.Members.GetValueOrDefault(InstructionMember) as NrbfDocument.Node;
                var text = (_doc.Resolve(node) as NrbfDocument.Text)?.Value ?? "";
                _cells.Add(new(y, x, cell.ClassName, text, node, Normalize(text) != null));
            }
            y++;
        }
        _editable = _cells.Where(c => c.Editable).ToList();
        if (_editable.Count == 0) throw new LadderFormatException("コピーした範囲に命令がありません。");

        var comments = _doc.Get(_doc.Root, "<CommentList>k__BackingField");
        if (_doc.Get(comments, "KeyValuePairs") is object?[] pairs)
            foreach (var pair in pairs)
            {
                if (_doc.Get(_doc.Resolve(pair), "key") is not NrbfDocument.Text key) continue;
                _commentKeys.Add(key);
                if (((NrbfDocument.Obj)_doc.Resolve(pair)!).Members.GetValueOrDefault("value") is NrbfDocument.Node node
                    && _doc.Resolve(node) is NrbfDocument.Text value) _comments.Add((key.Value, node, value.Value));
            }
    }

    /// <summary>
    /// FB やインライン ST のように、命令の文字として書き換えられない部品の種類。コピーしたときのまま貼り付けることになる。
    /// 実物のデータでまだ確かめていないので、名前から判断している。
    /// </summary>
    public List<string> FixedParts => _cells.Where(c => !c.Editable).Select(c => c.ClassName.Split('.', '+')[^1])
        .Where(n => n.Contains("FB") || n.Contains("Function") || n.Contains("InlineST", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();

    /// <summary>1つの命令として書き換えられる文字なら、空白をそろえた形を返す。</summary>
    private static string? Normalize(string text)
    {
        var lines = InstructionList.Parse(text);
        return lines is [{ IsStatement: false }] && lines[0].Note.Length == 0
            && InstructionList.Tokenize(text).SequenceEqual(lines[0].Args.Prepend(lines[0].Mnemonic)) ? lines[0].ToString() : null;
    }

    /// <summary>命令の一覧。左上のセルから右、下の順。</summary>
    public string Body => string.Join(Environment.NewLine, _editable.Select(c => Normalize(c.Text)));

    /// <summary>本文がこの回路に戻せる形か調べる。命令の種類と数は変えられない。</summary>
    public string? FindMismatch(IReadOnlyList<LadderLine> lines)
    {
        if (lines.Count != _editable.Count || lines.Any(l => l.IsStatement || l.Note.Length > 0))
            return $"GX Works3から取り込んだ回路は、命令の数を変えられません(元は{_editable.Count}行)";
        for (var i = 0; i < lines.Count; i++)
        {
            var original = InstructionList.Parse(_editable[i].Text)[0];
            var samePointer = original.IsPointer && lines[i].IsPointer && original.Mnemonic[0] == lines[i].Mnemonic[0];
            if (original.Mnemonic != lines[i].Mnemonic && !samePointer || original.Args.Count != lines[i].Args.Count)
                return $"{lines[i].LineNumber}行目: GX Works3から取り込んだ回路は、デバイス以外を変えられません(元は {original})";
        }
        return null;
    }

    /// <summary>命令を差し替えた、貼り付け用のデータを作る。</summary>
    /// <param name="comments">差し替えた後のデバイスのコメント。元のデータにコメントのあるデバイスだけ書き換える。</param>
    public List<ClipFormat> Build(IReadOnlyList<LadderLine> lines, PlcSeries series, IReadOnlyDictionary<string, string>? comments = null)
    {
        if (FindMismatch(lines) is { } error) throw new LadderFormatException(error);
        var edits = new List<(NrbfDocument.Node, byte[])>();
        var nextId = _doc.NextId;

        // 回路の中で、どのデバイスがどれに変わったか。コメントなど命令以外の文字に使う
        var devices = new Dictionary<string, string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var original = InstructionList.Parse(_editable[i].Text)[0];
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
                }
        }

        // 1. 命令以外の文字列のうち、デバイス名そのものを直す
        var newValue = new Dictionary<int, string>(); // 文字列の番号 → 書き換え後の値
        var instructionTexts = _editable.Select(c => c.Node).OfType<NrbfDocument.Text>().ToHashSet();
        foreach (var t in _doc.Texts)
        {
            newValue[t.Id] = t.Value;
            if (!instructionTexts.Contains(t) && devices.TryGetValue(Key(t.Value, series), out var to)) newValue[t.Id] = to;
        }
        // コメントの見出しが重なると貼り付け側で読めなくなるため、重なる分は元の名前に戻す
        var taken = new HashSet<string>();
        foreach (var k in _commentKeys.Where(k => !taken.Add(newValue[k.Id])).ToList())
        {
            newValue[k.Id] = k.Value;
            if (!taken.Add(k.Value))
                throw new LadderFormatException($"デバイスコメントが {k.Value} で重なるため作れません。別の番号にしてください。");
        }

        // 2. 命令。同じ文字列を複数のセルが共有していることがあるので、値が分かれるときは別の文字列にする
        var slots = lines.Select((l, i) => (_editable[i].Node, Value: l.ToString())).ToList();
        foreach (var c in _comments)
        {
            var value = c.Text;
            if (devices.TryGetValue(Key(c.Device, series), out var device)
                && comments?.FirstOrDefault(p => Key(p.Key, series) == Key(device, series)) is { Key: not null } found
                && found.Value != CommentTable.Clean(c.Text)) value = found.Value;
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
        return _formats.Select(f => f.Name != CellsFormat ? f
            : new ClipFormat { Name = f.Name, Data = _marked ? [.. SerializedMark, .. data] : data }).ToList();
    }

    /// <summary>X0 と X000 のような書き方の違いをそろえる。</summary>
    private static string Key(string text, PlcSeries series) =>
        Device.TryParse(text, series, out var prefix, out _, out var n) ? prefix + n : text;

    /// <summary>セルの並びのまま図にする。縦線の情報は読めないので描かない。</summary>
    public LadderDiagram CreateDiagram(IReadOnlyList<LadderLine> raw, IReadOnlyList<LadderLine> resolved, Func<LadderLine, string>? describe = null)
    {
        var index = _editable.Select((c, i) => (c, i)).ToDictionary(p => p.c, p => p.i);
        var ok = raw.Count == _editable.Count && resolved.Count == raw.Count;
        return LadderDiagram.CreateGrid(_cells.Where(c => c.Text.Length > 0 || c.ClassName.Contains("HLine")).Select(c =>
            index.TryGetValue(c, out var i) && ok
                ? new LadderDiagram.GridCell(c.Row, c.Column, resolved[i], raw[i], "")
                : new LadderDiagram.GridCell(c.Row, c.Column, null, null, c.Text)), describe);
    }
}
