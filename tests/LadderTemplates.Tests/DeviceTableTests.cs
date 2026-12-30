using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class DeviceTableTests
{
    private static DeviceTable Table(string body, params (string Name, string Default)[] vars) =>
        new(new() { Body = body, Variables = vars.Select(v => new TemplateVariable { Name = v.Name, Default = v.Default }).ToList() });

    private static string Devices(DeviceTable t, PlcSeries series = PlcSeries.IqR)
    {
        t.Update(series);
        return string.Join(" ", t.Rows.Select(r => r.Error.Length > 0 ? "!" : r.Device));
    }

    [Fact]
    public void Derived_rows_follow_until_changed()
    {
        var t = Table("LD M(n)\nAND M(n+1)\nOUT M(n+2)", ("n", "500"));
        Assert.Equal("M500 M501 M502", Devices(t));
        t.Rows[1].Typed = "700";
        Assert.Equal("M500 M700 M502", Devices(t));
        Assert.True(t.Rows[1].IsManual);
        t.Rows[0].Typed = "600"; // 個別に変えた番号は、n を変えても残る
        Assert.Equal("M600 M700 M602", Devices(t));
        t.Rows[1].Typed = null;
        Assert.Equal("M600 M601 M602", Devices(t));
        t.Rows[1].Typed = "M601"; // 自動と同じ番号を貼り付けても、固定にはならない
        Devices(t);
        t.Rows[0].Typed = "M800";
        Assert.Equal("M800 M801 M802", Devices(t));
        t.Rows[0].Typed = "L10"; // 種類を変えると、続きの番号も同じ種類になる
        Assert.Equal("L10 L11 L12", Devices(t));
        t.Rows[2].Typed = "L11";
        Devices(t);
        Assert.Contains("M(n+1)", t.Rows[2].Warning);
    }

    [Fact]
    public void Bad_numbers_are_errors()
    {
        var t = Table("LD X(n)\nOUT X(n+1)", ("n", "7"));
        Assert.Equal("X7 X10", Devices(t, PlcSeries.IqF));
        Assert.Equal("X7 X8", Devices(t));
        t.Rows[0].Typed = "8";
        Assert.Contains("!", Devices(t, PlcSeries.IqF));
        Assert.DoesNotContain("X(n)", t.Devices.Keys);
        t.Rows[0].Typed = "";
        Assert.StartsWith("!", Devices(t));
        Assert.Equal("入力してください", t.Rows[0].Error);
        Assert.Equal("M0 !", Devices(Table("LD M(n)\nOUT M(n-1)", ("n", "0"))));
        Assert.Equal("M8 !", Devices(Table("LD M(n)\nOUT Y(n)", ("n", "8")), PlcSeries.IqF));
    }

    [Fact]
    public void Other_kinds_of_variables()
    {
        // 番号の共用、{名前}、定数、先頭そのものを使わない回路
        Assert.Equal("D5 M5 M6", Devices(Table("LD M(n)\nAND M(n+1)\nMOV K1 D(n)", ("n", "5"))));
        var t = Table("OUT {タイマ} {設定値}\nMOV K(v) {a+1}", ("タイマ", "T0"), ("設定値", "K50"), ("v", "-5"), ("a", "D10"));
        Assert.Equal("T0 K50 K-5 D10 D11", Devices(t));
        Assert.False(t.Rows[3].IsUsed);
        t.Rows[1].Typed = "60";
        t.Rows[0].Typed = "起動ラベル";
        Assert.Equal("起動ラベル K60 K-5 D10 D11", Devices(t));
        Assert.Contains("ラベル", t.Rows[0].Warning);
    }

    [Fact]
    public void Bits_have_their_own_comment_row()
    {
        var t = Table("LD D(n).5\nMOV K1 D(n+1)", ("n", "2000"));
        Assert.Equal("D2000 D2000.5 D2001", Devices(t));
        t.Rows[0].Typed = "D3000";
        Assert.Equal("D3000 D3000.5 D3001", Devices(t));
    }

    // 以前の版が保存した見本 (変数名が日本語) も、いまの見本と同じになる
    [Fact]
    public void Old_samples_are_upgraded_unless_edited()
    {
        LadderTemplate Old(string body) => new()
        {
            Id = "sample-self-hold", Body = body,
            Variables = [new() { Name = "起動", Default = "X30" }, new() { Name = "停止", Default = "X1" }, new() { Name = "出力", Default = "Y0" }],
        };
        const string text = ";自己保持\nLD {起動}\nOR {出力}\nANI {停止}\nOUT {出力}";
        var t = Old(text);
        SampleTemplates.Upgrade(t);
        Assert.Equal(";自己保持\nLD X(n)\nOR Y(m)\nANI X(k)\nOUT Y(m)", t.Body.ReplaceLineEndings("\n"));
        Assert.Equal("30", t.Variables.Single(v => v.Name == "n").Default);
        Assert.Equal("○○起動PB", t.Comments["X(n)"]);
        var edited = Old(text + "\nOUT M5");
        SampleTemplates.Upgrade(edited);
        Assert.Contains("{起動}", edited.Body);
    }

    [Fact]
    public void Key_is_replaced_only_where_it_is_used() =>
        Assert.Equal("LD M(n)\nOUT L(k)\nAND L(k).5", TemplateEngine.ReplaceKey("LD M(n)\nOUT M(n + 1)\nAND M(n+1).5", "M(n+1)", "L(k)"));

    [Fact]
    public void Values_are_entered_as_numbers()
    {
        var t = Table("LD M(n)\nAND M(n+1)\nLD X(k)\nOUT {出力} K(v)", ("n", "500"), ("k", "1F"), ("出力", "T0"), ("v", "50"));
        Devices(t);
        var masters = t.Rows.Where(r => r.IsMaster).ToList();
        string Values() { Devices(t); return string.Join(" ", masters.Select(r => r.ValueText)); }
        Assert.Equal("500 1F T0 50", Values());
        t.Rows[1].Typed = "700"; // 個別の変更は、値の表で n を変えても残る
        foreach (var (row, text) in masters.Zip(["600", "F0", "T5", "-3"])) row.SetValue(text, PlcSeries.IqR);
        Assert.Equal("600 F0 T5 -3", Values());
        Assert.Equal("M600 M700 XF0 T5 K-3", Devices(t));
        masters[0].SetValue("L10", PlcSeries.IqR);
        Assert.Equal("L10 F0 T5 -3", Values());
        masters[0].SetValue("", PlcSeries.IqR);
        Assert.StartsWith("!", Devices(t));
    }
}
