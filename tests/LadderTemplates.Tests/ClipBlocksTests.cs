using System.Formats.Nrbf;
using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

/// <summary>
/// 回路を丸ごとコピーしたデータ (CopyPasteBlocks)。Data の見本は、GX Works3 1.130 の実物と同じ型の並びを
/// 作った回路で組み立てたもので、実物の記録は入れていない。
/// 中身: ステートメント、X10 と X11 の並列、Y11 と Y12 の分岐、比較接点と並列のタイマ、入出力が1つずつの FB。
/// </summary>
public class ClipBlocksTests
{
    private static List<ClipFormat> Load(string file)
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Data", file));
        return [new() { Name = ClipLadder.BlocksFormat, Data = Convert.FromBase64String(lines[1]) }];
    }

    private const string Circuits = "LD X10\nOUT Y10 ;起動のノート\nLD X11\nLD X10\nOUT Y11\nOUT Y12\nLD= D0 K10\nOUT T0 K50 ;*周辺ノート\nLD X11\nFBCALL FbPou FbPou_1\nin_a IN:\nout_a OUT:\nLD M0\nOUT Y0";
    private static string Text(IEnumerable<LadderLine> lines) => InstructionList.ToText(lines).ReplaceLineEndings("\n");

    /// <summary>作ったデータを、このアプリと Microsoft の読み取りの両方で読む。</summary>
    private static ClipLadder Reload(List<ClipFormat> formats)
    {
        NrbfDecoder.DecodeClassRecord(new MemoryStream(formats[0].Data, 16, formats[0].Data.Length - 16));
        return new(formats);
    }

    [Fact]
    public void Reads_everything_and_writes_the_same_data()
    {
        var formats = Load("blocks.txt");
        var clip = new ClipLadder(formats);
        Assert.Equal(";テスト\n" + Circuits, clip.Body.ReplaceLineEndings("\n"));
        Assert.Equal([("M0", "運転条件"), ("X10", "起動"), ("Y10", "ランプ")], clip.Comments);
        Assert.Empty(clip.FixedParts);
        Assert.Equal(formats[0].Data, clip.Build(InstructionList.Parse(clip.Body), PlcSeries.IqR)[0].Data);
    }

    [Fact]
    public void Replaces_devices_statements_notes_and_the_fb_instance()
    {
        var clip = new ClipLadder(Load("blocks.txt"));
        var lines = InstructionList.Parse(clip.Body.Replace("テスト", "搬送").Replace("起動のノート", "搬送のノート").Replace("X10", "X20").Replace("FbPou_1", "Hansou_1").Replace("M0", "M500"));
        var after = Reload(clip.Build(lines, PlcSeries.IqR, new Dictionary<string, string> { ["X20"] = "搬送開始", ["Y10"] = "ランプ" }));
        Assert.Equal(Text(lines), after.Body.ReplaceLineEndings("\n"));
        Assert.Contains("FBCALL FbPou Hansou_1", after.Body); // FB の名前は変わらない
        Assert.Equal([("M500", "運転条件"), ("X20", "搬送開始"), ("Y10", "ランプ")], after.Comments);
    }

    /// <summary>一緒に渡すデバイスコメントを、Microsoft の読み取りで読む。空の欄は除き、番号を付ける。</summary>
    private static List<string> DeviceComments(List<ClipFormat> formats)
    {
        var data = formats[0].Data;
        var root = NrbfDecoder.DecodeClassRecord(new MemoryStream(data, 16, data.Length - 16));
        var dictionary = root.GetClassRecord("<DeviceCommentList>k__BackingField")!;
        Assert.Equal(typeof(Dictionary<string, List<string>>).Name, dictionary.TypeName.Name);
        var pairs = ((SZArrayRecord<SerializationRecord>)dictionary.GetArrayRecord("KeyValuePairs")!).GetArray().Cast<ClassRecord>();
        return pairs.Select(p =>
        {
            var texts = ((SZArrayRecord<string>)p.GetClassRecord("value")!.GetArrayRecord("_items")!).GetArray();
            Assert.Equal(16, texts.Length);
            return p.GetString("key") + "=" + string.Join("|", texts.Select((t, i) => (t, i)).Where(t => t.t!.Length > 0).Select(t => $"{t.i + 1}:{t.t}"));
        }).ToList();
    }

    [Theory]
    [InlineData("blocks.txt")]
    [InlineData("blocks_without_statement.txt")]
    public void Device_comments_are_handed_over_with_the_circuit(string file)
    {
        var clip = new ClipLadder(Load(file));
        var lines = InstructionList.Parse(clip.Body.Replace("X10", "X020"));
        var formats = clip.Build(lines, PlcSeries.IqR, new Dictionary<string, string>
        {
            ["X020"] = "搬送開始", ["X20"] = "重なり", ["Y11"] = "弁", ["XA"] = "英字", ["D0"] = "", ["D0.5"] = "ビット", ["TS0"] = "接点", ["U3E0\\G100"] = "ユニット", ["起動SW"] = "ラベル",
        });
        // 見本の X10 のコメントは No.2 に入っている。ない場合は日本語の No.6
        Assert.Equal(["X20=2:搬送開始", "Y11=6:弁", "X0A=6:英字"], DeviceComments(formats));
        Assert.Equal(Text(lines), Reload(formats).Body.ReplaceLineEndings("\n"));
        // コメントを全部消したら、元のコメントも渡さない
        Assert.Empty(DeviceComments(clip.Build(lines, PlcSeries.IqR, new Dictionary<string, string>())));
        // ステートメントを足しても、番号がぶつからない
        lines = Circuit.SetStatements(clip.Split(lines)!, 3, ["追加"]);
        formats = clip.Build(lines, PlcSeries.IqR, Enumerable.Range(0, 40).ToDictionary(i => $"M{i}", i => $"コメント{i}"));
        Assert.Equal(Enumerable.Range(0, 40).Select(i => $"M{i}=6:コメント{i}"), DeviceComments(formats));
        Assert.Contains("追加", Reload(formats).Body);
    }

    [Theory]
    [InlineData("blocks.txt")]
    [InlineData("blocks_without_statement.txt")]
    public void Statements_can_be_added_and_removed(string file)
    {
        var clip = new ClipLadder(Load(file));
        var lines = InstructionList.Parse(clip.Body);
        var circuits = clip.Split(lines)!;
        Assert.Equal(4, circuits.Count);
        lines = Circuit.SetStatements(circuits, 0, []);
        Assert.Equal(Circuits, Reload(clip.Build(lines, PlcSeries.IqR)).Body.ReplaceLineEndings("\n"));
        lines = Circuit.SetStatements(clip.Split(lines)!, 0, ["1行目", "2行目"]);
        lines = Circuit.SetStatements(clip.Split(lines)!, 3, ["FBの回路"]);
        var after = Reload(clip.Build(lines, PlcSeries.IqR));
        Assert.Equal(Text(lines), after.Body.ReplaceLineEndings("\n"));
        Assert.Equal(["1行目", "2行目"], after.Split(lines)![0].Statements);
        // 回路の途中には入れられない
        lines.Insert(3, new(0, "", [], "途中"));
        Assert.NotNull(clip.FindMismatch(lines));
    }

    [Fact]
    public void New_ids_avoid_the_negative_ids_of_value_types()
    {
        // BinaryFormatter は -49 の番号を 49 として登録するので、重なると貼り付けで読めなくなる
        var doc = new NrbfDocument(Load("blocks.txt")[0].Data[16..]);
        var data = Load("blocks.txt")[0].Data[16..];
        var ids = Enumerable.Range(0, data.Length - 5).Where(i => data[i] == 1).Select(i => BitConverter.ToInt32(data, i + 1)).Where(i => i is < 0 and > -1000);
        Assert.True(doc.NextId > ids.Select(Math.Abs).Max());
    }

    [Fact]
    public void Diagram_has_vertical_lines()
    {
        var clip = new ClipLadder(Load("blocks.txt"));
        var lines = InstructionList.Parse(clip.Body);
        var d = clip.CreateDiagram(lines, lines);
        // X10 と X11 の右端 (1つ目の回路は、ステートメントの下の 0.5 から始まる) と、Y11 と Y12 の左端、3列使う比較接点の右端
        var vertical = d.Shapes.Where(s => s.Kind == ShapeKind.Line && s.X == s.X2 && s.X > 0 && s.X < d.Width).Select(s => (s.X, s.Y, s.Y2)).ToList();
        Assert.Equal([(1, 1, 2), (1, 3, 4), (3, 5, 6)], vertical);
        Assert.Equal([ShapeKind.FbInput, ShapeKind.FbOutput, ShapeKind.FbBox], d.Shapes.Where(s => s.Kind.ToString().StartsWith("Fb")).Select(s => s.Kind));
        Assert.Equal([(0, 2.5), (2.5, 4.5)], d.Circuits.Take(2));
    }

    [Fact]
    public void Broken_data_never_crashes()
    {
        var data = Load("blocks.txt")[0].Data;
        var random = new Random(1);
        for (var i = 0; i < 4000; i++)
        {
            var broken = (byte[])data.Clone();
            for (var k = 0; k < 3; k++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            try
            {
                var clip = new ClipLadder([new() { Name = ClipLadder.BlocksFormat, Data = broken }]);
                var lines = InstructionList.Parse(clip.Body);
                clip.CreateDiagram(lines, lines);
                clip.Build(Circuit.SetStatements(clip.Split(lines) ?? [], 0, ["a", "b", "c"]), PlcSeries.IqR);
            }
            catch (LadderFormatException) { }
        }
    }
}
