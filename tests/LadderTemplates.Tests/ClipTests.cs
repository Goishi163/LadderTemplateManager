using System.Formats.Nrbf;
using System.Text;
using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

/// <summary>
/// 見本そのものはこのリポジトリにないので、同じ構造のデータを [MS-NRBF] に従って組み立てて使う。
/// 書き換えた結果は Microsoft の System.Formats.Nrbf で読み直して確かめる。
/// </summary>
public class ClipTests
{
    private const string Ns = "Melco.GXW3.WorkWindow.Program.Ladder.Editor.Controller.CopyPaste.Data.";
    private const string Lib = "LadderEditor, Version=1.130.0.1";

    /// <summary>cells: 行ごとの命令。null は横線。同じ文字列は BinaryFormatter と同じく2回目から参照にする。</summary>
    internal static byte[] MakeCells(string?[][] cells, (string Key, string Value)[] comments, bool mark = true, bool share = true)
    {
        var m = new MemoryStream();
        var w = new BinaryWriter(m, new UTF8Encoding(false));
        if (mark) w.Write(new Guid("FD9EA796-3B13-4370-A679-56106BB288FB").ToByteArray());
        var next = 100;
        var strings = new Dictionary<string, int>();
        void Str(string s, bool allowShare = true)
        {
            if (allowShare && share && strings.TryGetValue(s, out var known)) { w.Write((byte)9); w.Write(known); return; }
            w.Write((byte)6); w.Write(strings[s] = next++); w.Write(s);
        }
        w.Write((byte)0); w.Write(1); w.Write(-1); w.Write(1); w.Write(0);
        w.Write((byte)12); w.Write(2); w.Write(Lib);
        // 一番外側
        w.Write((byte)5); w.Write(1); w.Write(Ns + "CopyPasteCells"); w.Write(2);
        w.Write("<LadderViewCellList>k__BackingField"); w.Write("<CommentList>k__BackingField");
        w.Write((byte)2); w.Write((byte)2); w.Write(2);
        w.Write((byte)9); w.Write(3);
        w.Write((byte)9); w.Write(4);
        // List<Cell[]>
        w.Write((byte)4); w.Write(3); w.Write("System.Collections.Generic.List`1[[Cell[]]]"); w.Write(3);
        w.Write("_items"); w.Write("_size"); w.Write("_version");
        w.Write((byte)2); w.Write((byte)0); w.Write((byte)0); w.Write((byte)8); w.Write((byte)8);
        w.Write((byte)9); w.Write(5); w.Write(cells.Length); w.Write(1);
        w.Write((byte)16); w.Write(5); w.Write(cells.Length + 2);
        for (var i = 0; i < cells.Length; i++) { w.Write((byte)9); w.Write(10 + i); }
        w.Write((byte)13); w.Write((byte)2);
        int inst = 0, line = 0;
        for (var i = 0; i < cells.Length; i++)
        {
            w.Write((byte)16); w.Write(10 + i); w.Write(cells[i].Length);
            foreach (var c in cells[i])
            {
                ref var info = ref c == null ? ref line : ref inst;
                var id = next++;
                if (info == 0)
                {
                    info = id;
                    w.Write((byte)5); w.Write(id); w.Write(Ns + (c == null ? "HLineCellCopyPasteCell" : "ContactCopyPasteCell")); w.Write(2);
                    w.Write("<Instruction>k__BackingField"); w.Write("<Width>k__BackingField");
                    w.Write((byte)1); w.Write((byte)0); w.Write((byte)8); w.Write(2);
                }
                else { w.Write((byte)1); w.Write(id); w.Write(info); }
                if (c == null) w.Write((byte)10); else Str(c);
                w.Write(12345);
            }
        }
        // Dictionary<string, string>
        w.Write((byte)4); w.Write(4); w.Write("System.Collections.Generic.Dictionary`2"); w.Write(1);
        w.Write("KeyValuePairs"); w.Write((byte)2);
        w.Write((byte)16); w.Write(6); w.Write(comments.Length);
        var pair = 0;
        foreach (var (key, value) in comments)
        {
            var id = next++;
            if (pair == 0)
            {
                pair = id;
                w.Write((byte)4); w.Write(id); w.Write("System.Collections.Generic.KeyValuePair`2"); w.Write(2);
                w.Write("key"); w.Write("value"); w.Write((byte)1); w.Write((byte)1);
            }
            else { w.Write((byte)1); w.Write(id); w.Write(pair); }
            Str(key); Str(value);
        }
        w.Write((byte)11);
        w.Write(new byte[7]); // GlobalSize の余白
        w.Flush();
        return m.ToArray();
    }

    internal static List<ClipFormat> Formats(byte[] cells) =>
        [new() { Name = ClipLadder.CellsFormat, Data = cells }, new() { Name = "Melco.GXW3.Other", Data = [1, 2, 3] }];

    private static (List<string?> Instructions, List<(string, string)> Comments) ReadWithMicrosoftReader(byte[] data)
    {
        var root = NrbfDecoder.DecodeClassRecord(new MemoryStream(data, 16, data.Length - 16));
        var rows = (SZArrayRecord<SerializationRecord>)root.GetClassRecord("<LadderViewCellList>k__BackingField")!.GetArrayRecord("_items")!;
        var instructions = rows.GetArray().OfType<SZArrayRecord<SerializationRecord>>()
            .SelectMany(r => r.GetArray()).Cast<ClassRecord>().Select(c => { Assert.Equal(12345, c.GetInt32("<Width>k__BackingField")); return c.GetString("<Instruction>k__BackingField"); }).ToList();
        var pairs = (SZArrayRecord<SerializationRecord>)root.GetClassRecord("<CommentList>k__BackingField")!.GetArrayRecord("KeyValuePairs")!;
        return (instructions, pairs.GetArray().Cast<ClassRecord>().Select(p => (p.GetString("key")!, p.GetString("value")!)).ToList());
    }

    private static readonly string?[][] Cells =
        [["LD M100", "ANI X1", null, "OUT M101"], ["OR M101", null, null, "MOV D0 D200"], ["LD M100", "AND M101", null, "OUT T0 K50"]];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Replaces_devices_and_stays_readable(bool share)
    {
        var clip = new ClipLadder(Formats(MakeCells(Cells, [("M100", "運転中"), ("X1", "停止"), ("D9", "無関係")], share: share)));
        var (body, vars) = TemplateEngine.DevicesToVariables(clip.Body, PlcSeries.IqR, false, group: true);
        Assert.Contains("LD M(n)", body);
        var values = vars.ToDictionary(v => v.Name, v => v.Default);
        values["n"] = "12345";
        values["m"] = "1F";
        var lines = TemplateEngine.Apply(InstructionList.Parse(body), values, PlcSeries.IqR);
        var result = clip.Build(lines, PlcSeries.IqR);
        var (instructions, comments) = ReadWithMicrosoftReader(result[0].Data);
        Assert.Equal(["LD M12345", "ANI X1F", null, "OUT M12346", "OR M12346", null, null, "MOV D0 D200",
            "LD M12345", "AND M12346", null, "OUT T0 K50"], instructions);
        Assert.Equal([("M12345", "運転中"), ("X1F", "停止"), ("D9", "無関係")], comments);
        Assert.Equal([1, 2, 3], result[1].Data);
        // コメントの表を直していれば、その文字で書き換わる
        Assert.Equal([("M100", "運転中"), ("X1", "停止"), ("D9", "無関係")], clip.Comments);
        var edited = clip.Build(lines, PlcSeries.IqR, new Dictionary<string, string> { ["M12345"] = "自動運転", ["X1F"] = "停止", ["D200"] = "追加" });
        Assert.Equal([("M12345", "自動運転"), ("X1F", "停止"), ("D9", "無関係")], ReadWithMicrosoftReader(edited[0].Data).Item2);
        // 作ったデータを、もう一度テンプレートとして読める
        Assert.StartsWith("LD M12345", new ClipLadder(result).Body);
    }

    [Fact]
    public void Shared_text_can_be_split()
    {
        var clip = new ClipLadder(Formats(MakeCells([["LD M0", "OUT Y0"], ["LD M0", "OUT Y1"]], [])));
        var result = clip.Build(InstructionList.Parse("LD M5\nOUT Y0\nLD M6\nOUT Y1"), PlcSeries.IqR);
        Assert.Equal(["LD M5", "OUT Y0", "LD M6", "OUT Y1"], ReadWithMicrosoftReader(result[0].Data).Instructions);
    }

    [Fact]
    public void Unchanged_values_give_the_same_data()
    {
        var data = MakeCells(Cells, [("M100", "a")]);
        var clip = new ClipLadder(Formats(data));
        Assert.Equal(data[..^7], clip.Build(InstructionList.Parse(clip.Body), PlcSeries.IqR)[0].Data);
    }

    [Fact]
    public void Comment_keys_never_collide()
    {
        var clip = new ClipLadder(Formats(MakeCells([["LD M0", "AND M1", "OUT Y0"]], [("M0", "a"), ("M1", "b")])));
        var result = clip.Build(InstructionList.Parse("LD M7\nAND M7\nOUT Y0"), PlcSeries.IqR);
        Assert.Equal([("M7", "a"), ("M1", "b")], ReadWithMicrosoftReader(result[0].Data).Comments);
        // 入れ替え
        result = clip.Build(InstructionList.Parse("LD M1\nAND M0\nOUT Y0"), PlcSeries.IqR);
        Assert.Equal([("M1", "a"), ("M0", "b")], ReadWithMicrosoftReader(result[0].Data).Comments);
    }

    /// <summary>構造体のメンバのコメントは、実物では「シリンダ.前進」のようにつながっている。</summary>
    [Fact]
    public void Member_comments_are_split_and_joined()
    {
        var clip = new ClipLadder(Formats(MakeCells([["LD 起動SW", "LD Cyl1.Open", "OUT Cyl1.Close"]], [("起動SW", "起動"), ("Cyl1.Open", "シリンダ.前進"), ("Cyl1.Close", ".")])));
        Assert.Equal([("起動SW", "起動"), ("Cyl1", "シリンダ"), ("Cyl1.Open", "前進"), ("Cyl1.Close", "")], clip.Comments);
        List<(string, string)> Comments(string body, Dictionary<string, string>? c = null) =>
            ReadWithMicrosoftReader(clip.Build(InstructionList.Parse(body), PlcSeries.IqR, c)[0].Data).Comments;
        Assert.Equal([("始動", "起動"), ("Arm.Open", "シリンダ.前進"), ("Arm.Close", ".")], Comments("LD 始動\nLD Arm.Open\nOUT Arm.Close"));
        Assert.Equal([("起動SW", "開始"), ("Arm.Open", "アーム.前進"), ("Arm.Close", "アーム.後退")], Comments("LD 起動SW\nLD Arm.Open\nOUT Arm.Close",
            new() { ["起動SW"] = "開始", ["Arm"] = "アーム", ["Arm.Open"] = "前進", ["Arm.Close"] = "後退" }));
        Assert.Equal([("X20", "起動"), ("M100", "前進"), ("M101", "")], Comments("LD X20\nLD M100\nOUT M101"));
    }

    [Fact]
    public void Structure_changes_are_refused()
    {
        var clip = new ClipLadder(Formats(MakeCells([["LD M0", "OUT Y0"]], [])));
        Assert.Null(clip.FindMismatch(InstructionList.Parse("LD M(n)\nOUT {Y0}")));
        Assert.NotNull(clip.FindMismatch(InstructionList.Parse("LDI M0\nOUT Y0")));
        Assert.NotNull(clip.FindMismatch(InstructionList.Parse("LD M0")));
        Assert.Throws<LadderFormatException>(() => new ClipLadder([]));
    }

    [Fact]
    public void Broken_data_never_crashes()
    {
        var data = MakeCells(Cells, [("M100", "a")]);
        var random = new Random(1);
        for (var i = 0; i < 4000; i++)
        {
            var broken = (byte[])data.Clone();
            for (var k = 0; k < 3; k++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            if (i % 4 == 0) broken = broken[..random.Next(broken.Length)];
            try
            {
                var clip = new ClipLadder(Formats(broken));
                clip.Build(InstructionList.Parse(clip.Body), PlcSeries.IqR);
            }
            catch (LadderFormatException) { }
        }
    }

    [Fact]
    public void Diagram_follows_the_cells()
    {
        var clip = new ClipLadder(Formats(MakeCells(Cells, [])));
        var lines = InstructionList.Parse(clip.Body);
        var d = clip.CreateDiagram(lines, lines);
        Assert.Equal(3, d.Height);
        Assert.Equal(5, d.Shapes.Count(s => s.Kind is ShapeKind.NormallyOpen or ShapeKind.NormallyClosed));
        Assert.Equal(7, d.Shapes.Count(s => s.Kind == ShapeKind.Line && s.Y == s.Y2));
    }

    [Fact]
    public void Clip_is_saved_with_the_template()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new TemplateStore(dir);
            var data = MakeCells(Cells, []);
            store.Save(new() { Id = "c", Name = "c", Body = "LD X0", Clip = Formats(data) });
            Assert.Equal(data, store.LoadAll(out _).Single(t => t.Id == "c").Clip![0].Data);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("St.K4Err")] // コメントの見出しに桁の指定が付くかどうかは、実物で確かめていない
    [InlineData("St.Err")]
    public void A_digit_designation_is_not_part_of_the_member_name(string key)
    {
        var clip = new ClipLadder(Formats(MakeCells([["LD SM400", "MOV St.K4Err D0", "MOV K2Flag D1"]], [(key, "状態.異常"), ("K2Flag", "旗")])));
        Assert.Equal([("St", "状態"), ("St.Err", "異常"), ("Flag", "旗")], clip.Comments);
        List<(string, string)> Comments(string body, Dictionary<string, string>? comments = null)
        {
            var formats = clip.Build(InstructionList.Parse(body), PlcSeries.IqR, comments);
            Assert.Equal(body, new ClipLadder(formats).Body.ReplaceLineEndings("\n"));
            return [.. new ClipLadder(formats).Comments];
        }
        Assert.Equal([("Body", "状態"), ("Body.Err", "警報"), ("Lamp", "灯")], Comments("LD SM400\nMOV Body.K4Err D0\nMOV K2Lamp D1",
            new() { ["Body"] = "状態", ["Body.Err"] = "警報", ["Lamp"] = "灯" }));
        Assert.Contains("異常", Comments("LD SM400\nMOV K4M100 D0\nMOV K2M200 D1", new() { ["M100"] = "異常", ["M200"] = "旗" })[0].Item2);
    }
}
