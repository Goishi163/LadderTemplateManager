using System.Text;
using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class DeviceMapTests
{
    private static LabelDefinition L(string name, string type, string device = "", string comment = "") => new() { Name = name, DataType = type, Device = device, Class = "VAR_GLOBAL", Comment = comment };
    private static StructDefinition Cyl(params (string, string)[] extra) => new()
    {
        Name = "stCyl", Members = [.. new[] { ("Open", "ビット"), ("Close", "ビット"), ("Pos", "ダブルワード[符号付き]"), ("Cnt", "ワード[符号付き]") }.Concat(extra).Select(m => new LabelDefinition { Name = m.Item1, DataType = m.Item2, Comment = m.Item1 + "の注釈" })],
    };

    private static (LabelAssignment A, Func<string> Run) Make(string body, LabelDefinition[] labels, DeviceMap? map = null, StructDefinition? cyl = null, string[]? used = null)
    {
        var lines = InstructionList.Parse(body);
        var a = new LabelAssignment([cyl ?? Cyl()], false) { Map = map };
        string Run() { a.Update(lines, lines, labels, used ?? [], PlcSeries.IqR); return InstructionList.ToText(a.Apply(lines)).ReplaceLineEndings("|"); }
        Run();
        return (a, Run);
    }
    private static DeviceMap Map(params string[] rows) => new(rows.Select(r => r.Split(' ')).Select(r => new MapRow(r[0], r[1], r.ElementAtOrDefault(2) ?? "ビット", "")));
    private static string[] Text(DeviceMap m) => m.Rows.Select(r => $"{r.Label} {r.Device}").ToArray();

    [Fact]
    public void 書き出した表を次のテンプレートで使うと_同じラベルは同じ番号になる()
    {
        var (a, run) = Make("LD Cyl1.Close\nOUT Lamp", [L("Lamp", "ビット"), L("Cyl1", "stCyl")]);
        a.Starts.Single().Typed = "M100";
        Assert.Equal("LD M102|OUT M100", run());
        var map = DeviceMap.Parse(a.ToMap(e => e.DefinitionComment).ToCsv());
        Assert.Equal(["Lamp M100", "Cyl1.Open M101", "Cyl1.Close M102"], Text(map)); // 使っていない Open も入る
        Assert.Equal("Closeの注釈", map.Rows[2].Comment);

        // 使っていなかった Open は表の番号、Cyl2 は続き。D はまだ表にないので、先頭を入れるまで空
        var (b, run2) = Make("LD Cyl1.Open\nOUT Cyl2.Close\nMOV Cyl1.Cnt D0", [L("Cyl2", "stCyl"), L("Cyl1", "stCyl")], map);
        Assert.Equal("LD M101|OUT M104|MOV Cyl1.Cnt D0", run2());
        Assert.Equal("M103～M104", b.Starts.Single(s => s.Kind == "ビット").Range);
        b.Starts.Single(s => s.Kind == "ワード").Typed = "D10";
        Assert.Equal("LD M101|OUT M104|MOV D12 D0", run2());
        Assert.Equal(["Lamp M100", "Cyl1.Open M101", "Cyl1.Close M102", "Cyl2.Open M103", "Cyl2.Close M104", "Cyl1.Pos D10", "Cyl1.Cnt D12"],
            Text(b.ToMap(_ => "")));
    }

    [Fact]
    public void 表と回路で使っている番号を避ける()
    {
        var (a, run) = Make("LD A\nOUT B\nOUT C", [L("A", "ビット"), L("B", "ビット"), L("C", "ビット(0..1)")], Map("Other M11", "X1 D5.3"), used: ["M13"]);
        a.Starts[0].Typed = "M10";
        Assert.Equal("LD M10|OUT M12|OUT M14", run());
        a.Starts[0].Typed = "D5.0"; // ほかのビットは使える
        Assert.Equal("LD D5.0|OUT D5.1|OUT D5.4", run());
        var (w, run2) = Make("MOV V D0", [L("V", "ワード[符号付き]")], Map("X1 D5.3"));
        w.Starts[0].Typed = "D5";
        Assert.Equal("MOV D6 D0", run2());
    }

    [Fact]
    public void 後から増えたメンバは空いている番号に入る()
    {
        var map = Map("Cyl1.Open M100", "Cyl1.Close M101", "Cyl2.Open M102", "Cyl2.Close M103");
        var (a, run) = Make("LD Cyl1.Open\nOUT Cyl1.Alarm\nOUT Cyl2.Alarm", [L("Cyl1", "stCyl"), L("Cyl2", "stCyl")], map, Cyl(("Alarm", "ビット")));
        Assert.Equal("LD M100|OUT M104|OUT M105", run()); // どちらも続きの番号はふさがっているので、空いている最後へ
        Assert.Equal("", a.Problem);
    }

    [Fact]
    public void ファイル名は構造体の名前から作る()
    {
        Assert.Equal("Cylinder.csv", DeviceMap.FileNameOf([("起動SW", ""), ("Cyl1", "Cylinder"), ("Cyl2", "Cylinder")]));
        Assert.Equal("起動SW.csv", DeviceMap.FileNameOf([("起動SW", "")]));
        Assert.Equal("Cylinderほか1件.csv", DeviceMap.FileNameOf([("Cyl1", "Cylinder"), ("Ax", "Axis"), ("Cyl2", "Cylinder")]));
        Assert.Equal("起動SWほか1件.csv", DeviceMap.FileNameOf([("起動SW", ""), ("停止SW", ""), ("起動SW", "")]));
        Assert.Equal("A_B.csv", DeviceMap.FileNameOf([("A/B", "")]));
        Assert.Equal("変換表.csv", DeviceMap.FileNameOf([]));
    }

    [Fact]
    public void 入出力の続きには付けない()
    {
        var (_, run) = Make("LD Cyl1.Open\nOUT Cyl1.Close", [L("Cyl1", "stCyl")], Map("Cyl1.Open X20", "Other M7"));
        Assert.Equal("LD X20|OUT M8", run());
    }

    [Fact]
    public void 番号を変えて書き出すと表も変わる()
    {
        var map = Map("Cyl1.Open M100", "Cyl1.Close M101", "Keep M5");
        var (a, run) = Make("LD Cyl1.Open\nOUT Cyl1.Close", [L("Cyl1", "stCyl")], map);
        Assert.Empty(a.Starts); // すべて表で決まる
        a.Rows[0].Typed = "M200";
        Assert.Equal("LD M200|OUT M201", run());
        Assert.Equal(["Cyl1.Open M200", "Cyl1.Close M201", "Keep M5"], Text(a.ToMap(_ => "")));
        a.Rows[0].Typed = null;
        Assert.Equal("LD M100|OUT M101", run());
    }

    [Fact]
    public void 型に合わない番号は出力しない()
    {
        var (a, run) = Make("LD A", [L("A", "ビット")], Map("A D0"));
        Assert.Equal("LD A", run());
        Assert.Contains("変換表の番号", a.Problem);
        Assert.Equal(["A D0"], Text(a.ToMap(_ => "")));
    }

    [Fact]
    public void 番号を省いた配列と割付けのあるラベルも書き出す()
    {
        var (a, run) = Make("LD Arr.2\nLD In\nMOV Data D0", [L("In", "ビット", "X10"), L("Data", "ワード[符号付き](0..2)")]);
        a.Starts.Single(s => s.Kind == "ワード").Typed = "D0";
        run();
        Assert.Subset(a.ToMap(_ => "").Rows.Select(r => $"{r.Label} {r.Device}").ToHashSet(), new HashSet<string> { "In X10", "Data[1] D1" });
    }

    [Fact]
    public void 重なりと型の違いと番号の違う行を知らせる()
    {
        var p = Map("A D0 ダブルワード", "B D1 ワード", "C D5", "D M1", "D M2", "E M3").FindProblems(PlcSeries.IqR);
        Assert.Equal(3, p.Count);
        Assert.Contains(p, x => x.StartsWith("D が2行以上"));
        Assert.Contains(p, x => x.StartsWith("B の D1 は、A と重なって"));
        Assert.Contains(p, x => x.StartsWith("C の D5"));
    }

    [Fact]
    public void Excelで保存し直したCSVも読める()
    {
        var text = "メモ,ラベル,デバイス,コメント\r\n1,\"Arr[0,1]\",m10,\"前進, \"\"後退\"\"\"\r\n,,,\r\n2,Cyl1.Open,,\r\n";
        foreach (var data in new[] { CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetBytes(text), Encoding.UTF8.GetBytes(text), [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(text)] })
        {
            var m = DeviceMap.Parse(data);
            Assert.Equal(new MapRow("Arr[0,1]", "M10", "", "前進, \"後退\""), m.Rows[0]);
            Assert.Equal(2, m.Rows.Count);
            Assert.Null(m.Find("Cyl1.Open"));
            Assert.Equal(Text(m), Text(DeviceMap.Parse(m.ToCsv())));
        }
        Assert.Throws<LadderFormatException>(() => DeviceMap.Parse("a,b\r\n"u8.ToArray()));
    }

    [Fact]
    public void 続きの番号は入出力を避け_大きさの分だけ後ろから付ける()
    {
        Assert.Equal("M8", Map("A X0", "B X1", "C M7").NextOf("ビット", PlcSeries.IqR));
        Assert.Equal("", Map("A Y0").NextOf("ビット", PlcSeries.IqR));
        Assert.Equal("D12", Map("A D10 ダブルワード").NextOf("ワード", PlcSeries.IqR));
        Assert.Equal("D17", Map("A D0 文字列(32)").NextOf("ワード", PlcSeries.IqR));
        Assert.Equal("B0A", Map("A B9").NextOf("ビット", PlcSeries.IqR));
    }
}
