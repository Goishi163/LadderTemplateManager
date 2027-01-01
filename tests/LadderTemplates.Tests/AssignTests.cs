using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class AssignTests
{
    private static readonly StructDefinition Cyl = new()
    {
        Name = "stCyl",
        Members =
        [
            new() { Name = "FwdCmd", DataType = "ビット", Comment = "前進指令" }, new() { Name = "Pos", DataType = "ダブルワード[符号付き]" },
            new() { Name = "FwdLS", DataType = "ビット" }, new() { Name = "Cnt", DataType = "ワード[符号付き]" }, new() { Name = "Sol", DataType = "ビット" },
        ],
    };
    private static LabelDefinition L(string name, string type, string device = "", string cls = "VAR_GLOBAL", string constant = "") =>
        new() { Name = name, DataType = type, Device = device, Class = cls, Constant = constant };

    private static (LabelAssignment, Func<string>) Make(string body, LabelDefinition[] labels, bool fb = false, string[]? used = null, StructDefinition[]? structs = null)
    {
        var lines = InstructionList.Parse(body);
        var a = new LabelAssignment(structs ?? [Cyl], fb);
        string Run() { a.Update(lines, lines, labels, used ?? [], PlcSeries.IqR); return InstructionList.ToText(a.Apply(lines)).ReplaceLineEndings("|"); }
        Run();
        return (a, Run);
    }
    private static AssignEntry Row(LabelAssignment a, string name) => a.Rows.Single(r => r.Name == name);

    [Fact]
    public void Members_follow_the_first_one_in_the_order_of_the_definition()
    {
        var (a, run) = Make("LD Cyl1.FwdLS\nOUT Cyl1.Sol\nLD Start\nMOV Cyl1.Cnt D0\nDMOV Cyl1.Pos D2", [L("Start", "ビット", "X0"), L("Cyl1", "stCyl")]);
        Assert.Contains("Cyl1.FwdLS", a.Problem);
        Row(a, "Cyl1.FwdLS").Typed = "m101";
        Row(a, "Cyl1.Pos").Typed = "D100";
        Assert.Equal("LD M101|OUT M102|LD X0|MOV D102 D0|DMOV D100 D2", run());
        Assert.Equal("", a.Problem);
        // 続きの1つを変えても、先頭を変えたときに残る。空にすると自動に戻る
        Row(a, "Cyl1.Sol").Typed = "Y10";
        Row(a, "Cyl1.FwdLS").Typed = "M200";
        Assert.StartsWith("LD M200|OUT Y10", run());
        Row(a, "Cyl1.Sol").Typed = null;
        Assert.StartsWith("LD M200|OUT M201", run());
        Row(a, "Cyl1.FwdLS").Typed = "D5.F";
        Assert.StartsWith("LD D5.F|OUT D6.0", run());
    }

    [Theory]
    [InlineData("ビット", "D0", false)]
    [InlineData("ビット", "D0.5", true)]
    [InlineData("ビット", "K4M0", false)]
    [InlineData("ビット", "TS0", true)]
    [InlineData("ビット", "U3E0\\G100.1", true)]
    [InlineData("ビット", "Other", false)]
    [InlineData("ビット", "K5", false)]
    [InlineData("ワード[符号付き]", "M0", false)]
    [InlineData("ワード[符号付き]", "K4M0", true)]
    [InlineData("ワード[符号付き]", "D0.5", false)]
    [InlineData("ワード[符号付き]", "W1F", true)]
    [InlineData("ワード[符号付き]", "U0\\G100", true)]
    [InlineData("ワード[符号付き]", "D100Z0", true)]
    [InlineData("単精度実数", "D100", true)]
    [InlineData("タイマ", "T0", true)]
    [InlineData("タイマ", "D0", false)]
    [InlineData("カウンタ", "T0", false)]
    [InlineData("ビット", "P0", false)]
    public void The_device_must_fit_the_data_type(string type, string device, bool ok) =>
        Assert.Equal(ok, LabelAssignment.Check(device, DataKind.Of(type)!, PlcSeries.IqR, out _) == null);

    [Fact]
    public void Bits_timers_arrays_and_constants()
    {
        var (a, run) = Make("LD wData.5\nOUT Tm K10\nLD Tm.S\nMOV Data[3] Tm.N\nMOV cMax Data[4]\nLD Buf[1].Sol\nMOV Data[i] D9",
            [L("wData", "ワード[符号なし]/ビット列[16ビット]", "D50"), L("Tm", "タイマ", "T3"), L("Data", "ワード[符号付き](0..9)", "D100"),
             L("cMax", "ワード[符号付き]", cls: "VAR_GLOBAL_CONSTANT", constant: "20"), L("Buf", "stCyl(0..3)")]);
        Assert.Contains("Data[i]", a.Problem); // 番号がラベルの要素は、決められない
        Row(a, "Data[i]").Typed = "D100Z0";
        Row(a, "Buf[1].Sol").Typed = "M5";
        Assert.Equal("LD D50.5|OUT T3 K10|LD TS3|MOV D103 TN3|MOV K20 D104|LD M5|MOV D100Z0 D9", run());
        Row(a, "wData").Typed = "K4M100";
        Assert.StartsWith("LD M105|", run());
    }

    [Fact]
    public void FB_instances_stay_as_labels()
    {
        const string body = "LD Start\nOUT FB_1.IN1\nFBCALL Fb FB_1\nIN1 IN:BOOL\nLD FB_1.OUT1\nOUT Lamp";
        var (a, run) = Make(body, [L("Start", "ビット", "X0"), L("Lamp", "ビット", "Y0"), L("FB_1", "Fb")], fb: true);
        Assert.Equal("LD X0|OUT FB_1.IN1|FBCALL Fb FB_1|IN1 IN:BOOL|LD FB_1.OUT1|OUT Y0", run());
        Assert.Equal(["FB_1"], a.Instances);
        // GX Works3 からコピーした回路は、FBCALL として読めない
        Assert.Equal(["FB_2"], Make("LD FB_2.OUT1\nOUT Y0", [L("FB_2", "Fb")], fb: true).Item1.Instances);
    }

    [Fact]
    public void Missing_definitions_and_overlaps_are_reported()
    {
        var (a, run) = Make("LD A1x\nOUT B1x\nDMOV Pos D0\nMOV Val D1", [L("Pos", "ダブルワード[符号付き]", "D100"), L("Val", "ワード[符号付き]", "D101")], used: ["M0"]);
        Row(a, "A1x").Typed = "D0"; // 接点なので、定義がなくてもビットとわかる
        Row(a, "B1x").Typed = "M0";
        run();
        Assert.NotEqual("", Row(a, "A1x").Error);
        Assert.Contains("回路の M0", Row(a, "B1x").Status);
        Assert.Contains("Val", Row(a, "Pos").Status);
        // 自分自身を含む構造体でも止まらない
        Make("LD R1x.A", [L("R1x", "Loop")], structs: [new() { Name = "Loop", Members = [new() { Name = "A", DataType = "Loop" }] }]);
    }

    [Fact]
    public void Rows_move_only_inside_their_group()
    {
        string[] rows = ["X0", "X1", "X2", "M0", "M1"];
        static string G(string s) => s[..1];
        Assert.Equal(["X1", "X0", "X2", "M0", "M1"], RowOrder.Step(rows, ["X1"], true, G));
        Assert.Equal(["X1", "X2", "X0", "M0", "M1"], RowOrder.Step(rows, ["X1", "X2"], true, G));
        Assert.Equal(["X2", "X0", "X1", "M0", "M1"], RowOrder.Step(rows, ["X0", "X1"], false, G));
        Assert.Null(RowOrder.Step(rows, ["X0", "M0"], true, G));
        Assert.Null(RowOrder.Step(rows, ["X2", "M1"], false, G));
        Assert.Equal(["X1", "X2", "X0", "M0", "M1"], RowOrder.MoveTo(rows, ["X0"], "X2", G));
        Assert.Equal(["X2", "X0", "X1", "M0", "M1"], RowOrder.MoveTo(rows, ["X2"], "X0", G));
        Assert.Null(RowOrder.MoveTo(rows, ["X0"], "M0", G));
    }

    private static AssignStart Start(LabelAssignment a, string kind) => a.Starts.Single(s => s.Kind == kind);

    [Fact]
    public void One_number_per_kind_fills_all_labels()
    {
        var (a, run) = Make("LD Cyl1.FwdLS\nOUT Cyl2.Sol\nLD Start\nOUT Lamp[1]\nMOV Cyl1.Cnt Count\nDMOV Cyl2.Pos D0\nOUT Tm K10",
            [L("Start", "ビット", "X0"), L("Lamp", "ビット(0..3)"), L("Count", "ワード[符号付き]"), L("Tm", "タイマ"), L("Cyl1", "stCyl"), L("Cyl2", "stCyl")]);
        Assert.Equal(["ビット", "ワード", "T"], a.Starts.Select(s => s.Kind));
        Start(a, "ビット").Typed = "m100";
        Start(a, "ワード").Typed = "D100";
        Start(a, "T").Typed = "T5";
        // 使っていない要素とメンバの分も空け、割付けのあるラベルはそのまま
        Assert.Equal("LD M105|OUT M109|LD X0|OUT M101|MOV D103 D100|DMOV D104 D0|OUT T5 K10", run());
        Assert.Equal("", a.Problem);
        Assert.Equal(["M100～M109", "D100～D106", "T5"], a.Starts.Select(s => s.Range));
        // 1つ直しても、ほかの番号は動かない。空にすると戻る
        Row(a, "Cyl1.FwdLS").Typed = "X10";
        Assert.StartsWith("LD X10|OUT M109|LD X0|OUT M101", run());
        Row(a, "Cyl1.FwdLS").Typed = null;
        Assert.StartsWith("LD M105|", run());
        // 消すと、割り付ける前に戻る
        Start(a, "ビット").Typed = "";
        run();
        Assert.Contains("Lamp[1]", a.Problem);
        Assert.Equal("", Start(a, "ビット").Range);
    }

    [Fact]
    public void A_changed_first_member_moves_only_its_own_label()
    {
        var (a, run) = Make("LD A.FwdCmd\nAND A.Sol\nOUT B.FwdCmd", [L("A", "stCyl"), L("B", "stCyl")]);
        Start(a, "ビット").Typed = "D10.E";
        Assert.Equal("LD D10.E|AND D11.0|OUT D11.1", run());
        Row(a, "A.FwdCmd").Typed = "M50";
        Assert.Equal("LD M50|AND M52|OUT D11.1", run());
    }

    [Fact]
    public void The_start_must_fit_and_undefined_labels_are_counted_one_by_one()
    {
        var (a, run) = Make("LD Foo.Open\nOUT Bar\nMOV Txt D0", [L("Txt", "文字列(32)")]);
        Start(a, "ビット").Typed = "D0";
        run();
        Assert.NotEqual("", Start(a, "ビット").Error);
        Assert.Contains("Foo.Open", a.Problem);
        Start(a, "ビット").Typed = "M7";
        Assert.Equal("LD M7|OUT M8|MOV Txt D0", run());
        Assert.Contains("Txt", a.Problem); // 長さがわからないので、まとめて決めない
        Assert.DoesNotContain(a.Starts, s => s.Kind == "ワード");
    }

    [Fact]
    public void Overlap_with_the_circuit_is_shown()
    {
        var (a, run) = Make("LD A\nOUT B", [L("A", "ビット"), L("B", "ビット")], used: ["M1"]);
        Start(a, "ビット").Typed = "M0";
        run();
        Assert.Contains("M1", Row(a, "B").Status);
        Assert.True(Row(a, "B").IsWarning);
        Assert.False(Row(a, "A").IsWarning);
    }
}
