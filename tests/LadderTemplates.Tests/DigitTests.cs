using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

/// <summary>「Cyl.K4Open」の K4 は、ビットを4点ずつまとめる桁の指定で、名前の一部ではない。</summary>
public class DigitTests
{
    [Theory]
    [InlineData("n.K4Err_warning_item", "n.Err_warning_item", "K4")]
    [InlineData("{n}.K4Err", "{n}.Err", "K4")]
    [InlineData("{n}.K1Err[2]", "{n}.Err[2]", "K1")]
    [InlineData("Cyl[0].Sub.k8Err", "Cyl[0].Sub.Err", "K8")]
    [InlineData("K2Flag", "Flag", "K2")]
    [InlineData("K4Flags[0]", "Flags[0]", "K4")]
    [InlineData("K4{n}", "{n}", "K4")]
    [InlineData("K4M0", "K4M0", "")]
    [InlineData("K40", "K40", "")]
    [InlineData("K9Flag", "K9Flag", "")]
    [InlineData("n.K4", "n.K4", "")]
    [InlineData("n.Err", "n.Err", "")]
    [InlineData("D0.5", "D0.5", "")]
    public void 桁の指定を名前から外す(string text, string name, string digit)
    {
        Assert.Equal(name, Label.RemoveDigit(text, out var found));
        Assert.Equal(digit, found);
    }

    [Fact]
    public void 登録すると名前だけが変数になりコメントはメンバに付く()
    {
        const string body = "LD St.Err\nMOV St.K4Err D0\nMOV K2Flag D1\nOUT Flag\nLD K1Motor";
        var (text, added) = TemplateEngine.DevicesToVariables(body, PlcSeries.IqR, false);
        Assert.Equal("LD {n}.Err|MOV {n}.K4Err D(m)|MOV K2{k} D(j)|OUT {k}|LD {p}", text.ReplaceLineEndings("|").TrimEnd('|'));
        Assert.Equal(["St", "0", "Flag", "1", "K1Motor"], added.Select(v => v.Default)); // 接点に使う K1Motor は名前
        Assert.Equal(["{n}.Err", "D(m)", "{k}", "D(j)", "{p}"], TemplateEngine.CommentKeys(InstructionList.Parse(text)));
        var t = new LadderTemplate { Body = text, Variables = added };
        var table = new DeviceTable(t);
        table.Rows.Single(r => r.Key == "{n}").Typed = "Body2";
        table.Rows.Single(r => r.Key == "{k}").Typed = "Flag2";
        table.Update(PlcSeries.IqR);
        Assert.Equal("Body2.Err", table.Rows.Single(r => r.Key == "{n}.Err").Device);
        var done = TemplateEngine.Apply(InstructionList.Parse(text), new Dictionary<string, string>(), PlcSeries.IqR, table.Devices);
        Assert.Equal("LD Body2.Err|MOV Body2.K4Err D0|MOV K2Flag2 D1|OUT Flag2|LD K1Motor", InstructionList.ToText(done).ReplaceLineEndings("|").TrimEnd('|'));
    }

    [Fact]
    public void 以前の版で登録したものも直す()
    {
        var t = new LadderTemplate
        {
            Body = "MOV {n}.K4Err {m}\nOUT {k}\nMOV {j} D0\nLD {p}",
            Variables = [new() { Name = "n", Default = "St" }, new() { Name = "m", Default = "K4Flag" }, new() { Name = "k", Default = "Flag" }, new() { Name = "j", Default = "K1Real" }, new() { Name = "p", Default = "K1Motor" }],
            Comments = new() { ["{n}.K4Err"] = "異常", ["{m}"] = "旗" },
            Order = ["{m}", "{n}.K4Err", "{n}"],
            Labels = [new() { Name = "K1Real", DataType = "ワード[符号付き]" }],
        };
        TemplateEngine.FixDigits(t);
        Assert.Equal("MOV {n}.K4Err K4{k}\nOUT {k}\nMOV {j} D0\nLD {p}", t.Body);
        Assert.Equal("異常", t.Comments["{n}.Err"]);
        Assert.Equal("旗", t.Comments["{k}"]);
        Assert.Equal(["{n}.Err", "{n}"], t.Order);
        Assert.Equal(["n", "k", "j", "p"], t.Variables.Select(v => v.Name));
        var body = t.Body;
        TemplateEngine.FixDigits(t);
        Assert.Equal(body, t.Body);
    }

    private static (LabelAssignment, Func<string>) Make(string body, params LabelDefinition[] labels)
    {
        var lines = InstructionList.Parse(body);
        var a = new LabelAssignment([new() { Name = "stErr", Members = [new() { Name = "Run", DataType = "ビット" }, new() { Name = "Err", DataType = "ビット" }, new() { Name = "Warn", DataType = "ビット" }, new() { Name = "K4Code", DataType = "ワード[符号付き]" }] }], false);
        string Run() { a.Update(lines, lines, labels, [], PlcSeries.IqR); return InstructionList.ToText(a.Apply(lines)).ReplaceLineEndings("|").TrimEnd('|'); }
        Run();
        return (a, Run);
    }

    [Fact]
    public void 実デバイスでは割り付けたデバイスに桁を付ける()
    {
        var (a, run) = Make("MOV S.K4Err D0\nLD S.Warn\nOUT B\nDMOV K8Flag D2\nMOV S.K4Code D4",
            new() { Name = "S", DataType = "stErr" }, new() { Name = "B", DataType = "ビット" }, new() { Name = "Flag", DataType = "ビット" });
        Assert.Equal(["B", "Flag", "S.Err", "S.Warn", "S.K4Code"], a.Rows.Select(r => r.Name));
        a.Starts.Single(s => s.Kind == "ビット").Typed = "M100";
        a.Starts.Single(s => s.Kind == "ワード").Typed = "D100";
        // B=M100、Flag は32点で M101～M132、S.Run=M133
        Assert.Equal("MOV K4M134 D0|LD M135|OUT M100|DMOV K8M101 D2|MOV D100 D4", run());
        Assert.Equal("", a.Problem);
        Assert.Equal("M100～M149", a.Starts[0].Range); // S.Err から16点の終わりまで空ける
        Assert.DoesNotContain(a.Rows, r => r.IsWarning);

        a.Rows.Single(r => r.Name == "S.Err").Typed = "D5.0";
        run();
        Assert.Contains("S.K4Err", a.Problem);
        a.Rows.Single(r => r.Name == "S.Err").Typed = "M95";
        run();
        Assert.Contains("重なって", a.Rows.Single(r => r.Name == "B").Status);
    }

    [Fact]
    public void 定義がなくてもビットとして扱う()
    {
        var (a, run) = Make("MOV X.K2Err D0\nMOV K4Foo D1");
        Assert.All(a.Rows, r => Assert.Equal("ビット", r.Kind.Name));
        a.Starts.Single().Typed = "M0";
        Assert.Equal("MOV K2M0 D0|MOV K4M8 D1", run());
    }

    [Fact]
    public void 配列は要素でも名前だけでも先頭から数える()
    {
        var (a, run) = Make("MOV K4Flags D0\nMOV K1Flags[4] D1\nOUT Next", new() { Name = "Flags", DataType = "ビット(0..15)" }, new() { Name = "Next", DataType = "ビット" });
        a.Starts.Single().Typed = "Y20";
        Assert.Equal("MOV K4Y20 D0|MOV K1Y24 D1|OUT Y30", run());
    }
}
