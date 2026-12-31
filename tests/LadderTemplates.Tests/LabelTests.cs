using System.Text;
using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class LabelTests
{
    private static string Lf(string s) => s.ReplaceLineEndings("\n");
    private static LadderTemplate Make(string body)
    {
        var (text, vars) = TemplateEngine.DevicesToVariables(body, PlcSeries.IqR, false, group: true);
        return new() { Body = Lf(text), Variables = vars };
    }

    [Theory]
    [InlineData("起動SW", "起動SW", "")]
    [InlineData("Cyl1.Open", "Cyl1", ".Open")]
    [InlineData("Cyl[1].Open", "Cyl[1]", ".Open")]
    [InlineData("Line.Cyl[2].Pos[0,1]", "Line", ".Cyl[2].Pos[0,1]")]
    [InlineData("wData.F", "wData", ".F")]
    [InlineData("tdRun.S", "tdRun", ".S")]
    [InlineData("Data[i]", "Data[i]", "")]
    [InlineData("D0", null, null)]
    [InlineData("D0.F", null, null)]
    [InlineData("D0.Open", null, null)]
    [InlineData("K4M0", null, null)]
    [InlineData("K50", null, null)]
    [InlineData("U3E0\\G100", null, null)]
    [InlineData("1abc", null, null)]
    [InlineData("a-b", null, null)]
    [InlineData("\"文字\"", null, null)]
    [InlineData("D0:U", null, null)]
    public void Labels_are_told_apart_from_devices(string text, string? root, string? member)
    {
        Assert.Equal(root != null, Label.TryParse(text, out var r, out var m));
        if (root != null) Assert.Equal((root, member), (r, m));
    }

    [Fact]
    public void One_struct_name_changes_all_members()
    {
        var t = Make("LD Cyl1.Open\nANI Cyl1.Close\nAND D0.F\nAND wData.5\nOUT 起動ランプ\nMOV Data[0] D0");
        Assert.Equal("LD {n}.Open\nANI {n}.Close\nAND D(m).F\nAND {k}.5\nOUT {j}\nMOV {p} D(m)", t.Body);
        var table = new DeviceTable(t);
        table.Update(PlcSeries.IqR);
        Assert.Equal(["Cyl1", "Cyl1.Open", "Cyl1.Close", "D0", "D0.F", "wData", "wData.5", "起動ランプ", "Data[0]"], table.Rows.Select(r => r.Device));
        Assert.All(table.Rows, r => Assert.Equal(("", ""), (r.Error, r.Warning)));
        table.Rows[0].Typed = "Cyl[2]";
        table.Update(PlcSeries.IqR);
        var done = Lf(InstructionList.ToText(TemplateEngine.Apply(InstructionList.Parse(t.Body), new Dictionary<string, string>(), PlcSeries.IqR, table.Devices)));
        Assert.StartsWith("LD Cyl[2].Open\nANI Cyl[2].Close\nAND D0.F", done);
        // メンバのある変数に、デバイスは入れられない。メンバのない変数なら、ラベルをデバイスに変えてもよい
        table.Rows[0].Typed = "M100";
        table.Rows[7].Typed = "Y10";
        table.Update(PlcSeries.IqR);
        Assert.Contains("構造体", table.Rows[0].Error);
        Assert.Equal(("", "Y10"), (table.Rows[7].Error, table.Devices["{j}"]));
        Assert.Equal("ラベル", DeviceGroup.Of("Cyl1.Open").Label);
    }

    private const string FbBody = ";*;FB BLK START\nLD input1\nOUT FB_Counter.IN1\nFBCALL FbPou (FB_Counter)\nIN1 IN:BOOL\nOut1 OUT:BOOL\nLD FB_Counter.OUT1\nOUT output1\n;*;FB BLK END";

    /// <summary>マニュアル (SH-081214) のファンクションブロックの記載例。</summary>
    [Fact]
    public void Function_blocks_are_one_circuit()
    {
        var t = Make(FbBody);
        Assert.Equal(";*;FB BLK START\nLD {n}\nOUT {m}.IN1\nFBCALL FbPou {m}\nIN1 IN:BOOL\nOut1 OUT:BOOL\nLD {m}.OUT1\nOUT {k}\n;*;FB BLK END", t.Body);
        Assert.Empty(TemplateEngine.FindProblems(t.Body));
        var table = new DeviceTable(t);
        Assert.Equal("FbPou", table.Rows.Single(r => r.Key == "{m}").FbType);
        table.Rows.Single(r => r.Key == "{m}").Typed = "FB_2";
        table.Update(PlcSeries.IqR);
        var done = TemplateEngine.Apply(InstructionList.Parse(t.Body), new Dictionary<string, string>(), PlcSeries.IqR, table.Devices);
        var d = LadderDiagram.Create(done, done);
        Assert.Equal(0, d.ErrorCount);
        var box = d.Shapes.Single(s => s.Kind == ShapeKind.FbBox);
        Assert.Equal(("FbPou", "FB_2"), (box.Text, box.SubText));
        // 行間ステートメントの表では、FB の回路ブロック全体が1つの回路になる
        Assert.Single(Circuit.Split([new(0, "", [], "説明"), .. done]).Single().Statements);
        Assert.Equal("FBCALL A B", InstructionList.Parse("fbcall A(B)")[0].ToString());
        Assert.Equal("FBCALL A M(n)", InstructionList.Parse("FBCALL A M(n)")[0].ToString());
    }

    [Fact]
    public void Label_tables_are_read_with_and_without_headers()
    {
        var a = LabelTable.Parse("起動SW\tビット\tVAR_GLOBAL\tX0\t\t\t○○起動\r\nCyl1\tSTRUCT1(0..1)\tVAR_GLOBAL\t詳細設定\t\t\t\r\n");
        Assert.Equal(("起動SW", "ビット", "X0", "○○起動", ""), (a[0].Name, a[0].DataType, a[0].Device, a[0].Comment, a[1].Device));
        Assert.Equal("STRUCT1", LabelTable.TypeName(a[1].DataType));
        // 行番号も一緒にコピーした場合と、ローカルラベル
        Assert.Equal(("a", "K1", "説明"), LabelTable.Parse("1\ta\tワード[符号付き]\tVAR_CONSTANT\t\tK1\t説明").Select(l => (l.Name, l.Constant, l.Comment)).Single());
        // 構造体のメンバはクラスが空
        Assert.Equal(["Open", "Close"], LabelTable.Parse("Open\tビット\t\t\t\t開\nClose\tビット\t\t\t\t閉").Select(l => l.Name));
        // 簡易表示の表。ローカルラベルは3列、グローバルラベルは4列
        Assert.Equal([("起動SW", "ビット", "", "起動"), ("運転中", "ビット", "", "")],
            LabelTable.Parse("起動SW\tビット\t起動\r\n運転中\tビット\t\r\n").Select(l => (l.Name, l.DataType, l.Class, l.Comment)));
        Assert.Equal([("G起動", "ビット", "VAR_GLOBAL", "G起動")], LabelTable.Parse("G起動\tビット\tG起動\t0\r\n").Select(l => (l.Name, l.DataType, l.Class, l.Comment)));
        // 詳細表示のグローバルラベルは12列
        Assert.Equal([("G起動", "M100", "G起動")], LabelTable.Parse("G起動\tビット\tVAR_GLOBAL\tM100\t\t\tG起動\t\t\t\t\t0\r\n").Select(l => (l.Name, l.Device, l.Comment)));
        // 簡易表示の表を上から貼り付けても、割付けなどは消えない
        List<LabelDefinition> labels = LabelTable.Parse("A\tビット\tVAR_GLOBAL\tM1\t1\t\t旧\r\n");
        LabelTable.Merge(labels, LabelTable.Parse("A\tビット\t新\t0\r\n"));
        Assert.Equal([("A", "VAR_GLOBAL", "M1", "1", "新")], labels.Select(l => (l.Name, l.Class, l.Device, l.Initial, l.Comment)));
        // 出力は、GX Works3 で行をコピーしたときと同じ文字になる
        const string copied = "G起動\tビット\tVAR_GLOBAL\tM100\t\t\tG起動\t\t\t\t\t0\r\n";
        Assert.Equal(copied, CommentTable.ToExcel(LabelTable.ToRows(LabelTable.Parse(copied), true)));
        // 見出しがあれば、列の順番は自由
        Assert.Equal(("b", "ビット", "x"), LabelTable.Parse("クラス\tデータ型\tラベル名\tコメント\nVAR\tビット\tb\tx").Select(l => (l.Name, l.DataType, l.Comment)).Single());
        foreach (var global in new[] { true, false })
        {
            var csv = LabelTable.BuildCsv(a, global);
            var back = LabelTable.ReadCsv(Encoding.UTF8.GetBytes(csv));
            Assert.Equal(("起動SW", global ? "X0" : "", "○○起動"), (back[0].Name, back[0].Device, back[0].Comment));
        }
        // GX Works3 1.130 が書き出したローカルラベルの CSV と同じ形 (27列、行末は LF、型は BOOL など)
        LabelDefinition[] real = [new() { Name = "FbPou_1", DataType = "FbPou", Class = "VAR" }, new() { Name = "起動SW", DataType = "ビット", Class = "VAR" }];
        var text = LabelTable.BuildCsv(real, false);
        Assert.StartsWith("\"（プロジェクト未設定）\"\n\"クラス\"\t\"ラベル名\"\t\"データ型\"\t", text);
        Assert.EndsWith("\n\"VAR\"\t\"起動SW\"\t\"BOOL\"" + string.Concat(Enumerable.Repeat("\t\"\"", 24)) + "\n", text);
        Assert.Equal(["FbPou", "ビット"], LabelTable.ReadCsv(Encoding.UTF8.GetBytes(text)).Select(l => l.DataType));
        foreach (var (screen, file) in new[] { ("ビット(0..9)", "ARRAY [0..9] OF BOOL"), ("文字列(32)", "STRING[32]"), ("ワード[符号なし]/ビット列[16ビット]", "WORD"),
            ("STRUCT1(0..1)", "ARRAY [0..1] OF STRUCT1"), ("文字列(32)(0..1)", "ARRAY [0..1] OF STRING[32]"), ("FbPou", "FbPou") })
            Assert.Equal((file, screen), (LabelTable.ToCsvType(screen), LabelTable.ToScreenType(file)));
        Assert.EndsWith("\t\"外部機器からのアクセス\"", LabelTable.BuildCsv(real, true).Split('\n')[1]);
        Assert.Throws<LadderFormatException>(() => LabelTable.ReadCsv("a,b"u8.ToArray()));
        Assert.True(LabelTable.IsBasicType("ワード[符号なし]/ビット列[16ビット](0..2)"));
        Assert.True(LabelTable.IsBasicType("文字列[Unicode](32)"));
        Assert.False(LabelTable.IsBasicType("STRUCT1"));
    }

    [Fact]
    public void Definitions_follow_the_new_names()
    {
        LabelDefinition[] labels = [new() { Name = "Cyl", DataType = "STRUCT1(0..3)" }, new() { Name = "起動", DataType = "ビット" }, new() { Name = "予備" }];
        var r = LabelTable.Resolve(labels, [("Cyl[1]", "Arm[1]"), ("Cyl[2]", "Cyl[2]"), ("起動", "M100")]);
        Assert.Equal(["Arm", "Cyl", "予備"], r.Select(x => x.Result.Name));
        Assert.Equal("STRUCT1(0..3)", r[0].Result.DataType);
        Assert.Equal("Cyl", labels[0].Name);
    }

    [Fact]
    public void Data_types_are_guessed_only_when_certain()
    {
        var lines = InstructionList.Parse("LD {a}\nMOV {b} {c}\nLD {d}.Open\nFBCALL FB1 {e}\nLD= {b} K1\nOUT {f} K50");
        StructDefinition[] structs = [new() { Name = "S1", Members = [new() { Name = "Open" }] }, new() { Name = "S2", Members = [new() { Name = "X" }] }];
        Assert.Equal(["ビット", "", "", "S1", "FB1", ""], "abcdef".Select(v => LabelTable.GuessType(lines, v.ToString(), "L", structs)));
    }

    [Fact]
    public void Labels_in_copied_cells_are_replaced()
    {
        var clip = new ClipLadder(ClipTests.Formats(ClipTests.MakeCells([["LD Cyl1.Open", "OUT 起動"]], [("Cyl1.Open", "開"), ("起動", "a")])));
        var result = clip.Build(InstructionList.Parse("LD Cyl2.Open\nOUT 運転"), PlcSeries.IqR);
        var back = new ClipLadder(result);
        Assert.Equal("LD Cyl2.Open\nOUT 運転", Lf(back.Body));
        Assert.Equal(["Cyl2.Open", "運転"], back.Comments.Select(c => c.Device));
        Assert.Empty(clip.FixedParts);
    }

    [Fact]
    public void Placeholders_in_label_names_are_replaced()
    {
        var t = Make("LD ○○起動\nOUT Y0");
        var table = new DeviceTable(t) { Replace = s => s.Replace("○○", "搬送") };
        table.Update(PlcSeries.IqR);
        Assert.Equal("搬送起動", table.Devices["{n}"]);
    }

    [Theory]
    [InlineData("LD X0\nOUT Y0\nAND D0.F", false, false, false)]
    [InlineData("LD 起動\nOUT Y0", true, false, false)]
    [InlineData("LD wData.5\nOUT Y0", true, false, false)]
    [InlineData("LD Cyl1.Open\nOUT Y0", true, true, false)]
    [InlineData("LD X0\nOUT FB_1.IN1\nFBCALL Fb FB_1\nIN1 IN:BOOL", false, false, true)]
    public void Old_templates_are_checked_by_their_contents(string body, bool labels, bool structs, bool fbs)
    {
        var t = Make(body);
        t.Name = "A";
        t.InferUses();
        Assert.Equal((labels, structs, fbs), (t.UsesLabels, t.UsesStructs, t.UsesFbs));
        // 利用者が外したチェックは、開き直しても付け直さない。定義も残る
        t.UsesLabels = false;
        t.Labels.Add(new() { Name = "起動" });
        var back = TemplateExchange.Read(TemplateExchange.Export([t], PlcSeries.IqR)).Templates[0];
        back.InferUses();
        Assert.False(back.UsesLabels);
        Assert.Single(back.Labels);
    }

    [Fact]
    public void Statements_are_set_per_circuit_and_the_diagram_knows_where_each_circuit_is()
    {
        var lines = InstructionList.Parse(";一\nLD X0\nOUT Y0\nP0\nLD X1\nOUT Y1\n;*;FB BLK START\nLD X2\nOUT FB_1.IN1\nFBCALL Fb FB_1\nIN1 IN:BOOL\n;*;FB BLK END\nLD X3\nOUT Y3");
        var circuits = LadderDiagram.Create(lines, lines).Circuits;
        Assert.Equal(Circuit.Split(lines).Count, circuits.Count);
        Assert.Equal(4, circuits.Count);
        Assert.Equal(0, circuits[0].Top);
        for (var i = 1; i < 4; i++) { Assert.True(circuits[i].Top > circuits[i - 1].Top); Assert.Equal(circuits[i - 1].Bottom, circuits[i].Top); }

        var set = Circuit.SetStatements(lines, 2, ["二", "", " 三 "]);
        Assert.Equal(["二", "三"], Circuit.Split(set)[2].Statements);
        Assert.Equal(["一"], Circuit.Split(set)[0].Statements);
        Assert.Equal(InstructionList.ToText(lines), InstructionList.ToText(Circuit.SetStatements(set, 2, [""])));
        // 入力中は、空の行も場所を取る
        var editing = Circuit.SetStatements(lines, 1, ["", ""], keepBlank: true);
        Assert.Equal(circuits[1].Bottom + 1, LadderDiagram.Create(editing, editing).Circuits[1].Bottom);
    }
}
