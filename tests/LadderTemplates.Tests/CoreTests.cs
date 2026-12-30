using System.Text;
using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class CoreTests
{
    private static LadderDiagram Diagram(string body)
    {
        var lines = InstructionList.Parse(body);
        return LadderDiagram.Create(lines, lines);
    }

    [Theory]
    [InlineData("X7", 1, PlcSeries.IqF, "X10")]
    [InlineData("X7", 1, PlcSeries.IqR, "X8")]
    [InlineData("X9", 1, PlcSeries.IqR, "X0A")]
    [InlineData("X00F", 1, PlcSeries.IqR, "X010")]
    [InlineData("W1F", 1, PlcSeries.IqF, "W20")]
    [InlineData("M99", 1, PlcSeries.IqF, "M100")]
    [InlineData("d10", -3, PlcSeries.IqF, "D7")]
    [InlineData("K5", 2, PlcSeries.IqF, "K7")]
    [InlineData("K4M0", 16, PlcSeries.IqF, "K4M16")]
    [InlineData("D0Z1", 1, PlcSeries.IqF, "D1Z1")]
    [InlineData("SB0F", 1, PlcSeries.IqR, "SB10")]
    public void Add_keeps_radix(string value, int offset, PlcSeries series, string expected) =>
        Assert.Equal(expected, Device.Add(value, offset, series));

    [Fact]
    public void Add_rejects_labels_and_negative()
    {
        Assert.Throws<LadderFormatException>(() => Device.Add("bStart", 1, PlcSeries.IqF));
        Assert.Throws<LadderFormatException>(() => Device.Add("M0", -1, PlcSeries.IqF));
    }

    [Theory]
    [InlineData("X10", PlcSeries.IqF, true)]
    [InlineData("X18", PlcSeries.IqF, false)]
    [InlineData("X18", PlcSeries.IqR, true)]
    [InlineData("X1F", PlcSeries.IqR, true)]
    [InlineData("", PlcSeries.IqF, false)]
    [InlineData("M 1", PlcSeries.IqF, false)]
    [InlineData("起動ラベル", PlcSeries.IqF, true)]
    [InlineData("K-10", PlcSeries.IqF, true)]
    public void Validation(string value, PlcSeries series, bool ok) =>
        Assert.Equal(ok, Device.FindError(value, series, out _) == null);

    [Fact]
    public void Apply_fills_variables_and_leaves_missing()
    {
        var lines = InstructionList.Parse("LD {a}\nMOV {b} {c+1} ;メモ {a}\nEND");
        var r = TemplateEngine.Apply(lines, new Dictionary<string, string> { ["a"] = "X0", ["c"] = "D9" }, PlcSeries.IqF);
        Assert.Equal(["LD X0", "MOV {b} D10 ;メモ X0"], r.Select(l => l.ToString()));
    }

    [Fact]
    public void Substituted_value_is_not_substituted_again()
    {
        var lines = InstructionList.Parse("LD {X0}\nOUT {X1}");
        var r = TemplateEngine.Apply(lines, new Dictionary<string, string> { ["X0"] = "X1", ["X1"] = "X0" }, PlcSeries.IqF);
        Assert.Equal(["LD X1", "OUT X0"], r.Select(l => l.ToString()));
    }

    [Fact]
    public void Csv_matches_manual_format()
    {
        var csv = GxWorks3Csv.Build("P", "RCPU R08", InstructionList.Parse(";見出し\nLD X0\nMOV D0 D1 ;メモ\nP0 ;飛び先\nLD \"a\"\"b\""));
        var rows = csv.Split("\r\n");
        Assert.Equal("\"P\"", rows[0]);
        Assert.Equal("\"機種情報:\"\t\"RCPU R08\"", rows[1]);
        Assert.Equal("\"0\"\t\"見出し\"\t\"\"\t\"\"\t\"\"\t\"\"\t\"\"", rows[3]);
        Assert.Equal("\"1\"\t\"\"\t\"LD\"\t\"X0\"\t\"\"\t\"\"\t\"\"", rows[4]);
        Assert.Equal("\"2\"\t\"\"\t\"MOV\"\t\"D0\"\t\"\"\t\"\"\t\"\"", rows[5]);
        Assert.Equal("\"3\"\t\"\"\t\"\"\t\"D1\"\t\"\"\t\"\"\t\"メモ\"", rows[6]);
        Assert.Equal("\"4\"\t\"\"\t\"P0\"\t\"\"\t\"\"\t\"飛び先\"\t\"\"", rows[7]);
        Assert.Contains("\"\"\"a\"\"\"\"b\"\"\"", rows[8]);
        Assert.StartsWith("\"6\"\t\"\"\t\"END\"", rows[9]);
        Assert.Equal("", rows[10]);
    }

    [Fact]
    public void Csv_file_is_utf16le_with_bom_and_round_trips()
    {
        var path = Path.GetTempFileName();
        const string body = ";見出し\nLD X0\nOUT T0 K50 ;メモ\nP0 ;飛び先\nLD$= D0 \"a b\"\nOUT Y0";
        GxWorks3Csv.Write(path, GxWorks3Csv.Build("P", "FX5CPU FX5U", InstructionList.Parse(body)));
        var bytes = File.ReadAllBytes(path);
        File.Delete(path);
        Assert.Equal([0xFF, 0xFE], bytes[..2]);
        var r = GxWorks3Csv.Read(bytes);
        Assert.Equal("FX5CPU FX5U", r.ModuleInfo);
        Assert.Equal(body, r.Body.ReplaceLineEndings("\n"));
    }

    // マニュアル SH-081214 の記載例にある、すべての書き方
    [Fact]
    public void Reads_every_layout_in_the_manual()
    {
        string[] rows =
        [
            "Project1", "Module Type Information:\tRCPU R08",
            "Step No.\tLine Statement\tInstruction\tI/O (Device)\tBlank\tP/I Statement\tNote",
            "0\t\tMOV\tD0", "1\t\t\tD1", "2\t\tMOV D0 D1", "3\t\tMOV\tD0 D1", "4\t\tMOV D0\tD1",
            "5\t*state", "6\t\t;state",
            "7\t\tP0", "8\t\t\t\t\tPIstate", "9\t\tP0\t\t\tPIstate", "10\t\tP0;PIstate", "11\t\tP0", "12\t\t[PIstate",
            "13\t\tOUT\tY0", "14\t\t\t\t\t\tnote", "15\t\tOUT\tY0\t\t\tnote", "16\t\tOUT Y0;note",
            "17\t\tMOV\tD0 D1;note", "18\t\tOUT Y0", "19\t\t<note", "20\t\tEND",
        ];
        var r = GxWorks3Csv.Read(Encoding.UTF8.GetBytes(string.Join("\r\n", rows)));
        Assert.Equal("RCPU R08", r.ModuleInfo);
        var expected = Enumerable.Repeat("MOV D0 D1", 4).Append(";*state").Append(";state")
            .Concat(Enumerable.Repeat("P0 ;PIstate", 4))
            .Concat(Enumerable.Repeat("OUT Y0 ;note", 3)).Append("MOV D0 D1 ;note").Append("OUT Y0 ;note");
        Assert.Equal(expected, r.Body.ReplaceLineEndings("\n").Split('\n'));
    }

    [Fact]
    public void Read_rejects_other_files()
    {
        Assert.Throws<LadderFormatException>(() => GxWorks3Csv.Read("a,b\n1,2"u8.ToArray()));
        Assert.Throws<LadderFormatException>(() => GxWorks3Csv.Read([]));
    }

    [Fact]
    public void Devices_become_variables()
    {
        var (body, added) = TemplateEngine.DevicesToVariables(
            "LD X0\nAND SM400\nOR {既存}\nMOV K4M0 D0Z1\nOUT T0 K50\nLD=\tD0.F U3\\G100", PlcSeries.IqF, false);
        Assert.Equal("LD X(n)\nAND SM(m)\nOR {既存}\nMOV K4M(k) D(j)Z(p)\nOUT T(q) K50\nLD= D(j).F {r}",
            body.ReplaceLineEndings("\n"));
        Assert.Equal(["0", "400", "0", "0", "1", "0", "U3\\G100"], added.Select(v => v.Default));
        var (withK, addedK) = TemplateEngine.DevicesToVariables("OUT T0 K-5", PlcSeries.IqF, true);
        Assert.All(addedK, v => Assert.True(TemplateEngine.IsValidName(v.Name)));
        Assert.Equal("OUT T0 K-5", TemplateEngine.Substitute(withK, addedK.ToDictionary(v => v.Name, v => v.Default), PlcSeries.IqF));
    }

    // デバイス番号は、種類を問わず1つも固定のまま残さない
    [Fact]
    public void Every_device_becomes_a_variable()
    {
        const string body = "LD SM400\nAND SM412\nMOV D2000 D2001\nMOV K4M100Z2 @D3000\nMOV U3E0\\G100 J1\\W1F\nMC N0 M50\n"
            + "BCD D5000 ZR9\nOUT #M7\nLD= SD8 W0A\nLD D2000.5\nCALL P5\nFEND\nP5\nMOV TN9 R0\nGP.READ U0 D7000";
        var (text, added) = TemplateEngine.DevicesToVariables(body, PlcSeries.IqR, false, group: true);
        Assert.Empty(TemplateEngine.FindProblems(text));
        Assert.Empty(TemplateEngine.DevicesToVariables(text, PlcSeries.IqR, false, group: true).Added);
        Assert.Contains("MOV D(k) D(k+1)", text);
        Assert.Contains("AND SM(m)", text);
        Assert.DoesNotMatch("[A-Z][0-9]+[^A-Z(]", text.Replace("K4", ""));
        string Named(string device) => added.Single(v => device.EndsWith(v.Default) && TemplateEngine.Substitute(text, new Dictionary<string, string> { [v.Name] = v.Default }, PlcSeries.IqR).Contains(device)).Name;
        // 初期値のままなら元の回路に戻り、変えた番号は使っている場所すべてに入る
        var values = added.ToDictionary(v => v.Name, v => v.Default);
        Assert.Equal(body, Apply(text, PlcSeries.IqR, values.Select(p => (p.Key, p.Value)).ToArray()));
        (values["k"], values[Named("P5")], values[Named("Z2")], values[Named("U3E0\\G100")]) = ("8000", "12", "7", "U3E1\\G5");
        var result = Apply(text, PlcSeries.IqR, values.Select(p => (p.Key, p.Value)).ToArray());
        Assert.Contains("MOV D8000 D8001", result);
        Assert.Contains("LD D8000.5", result);
        Assert.Contains("CALL P12\nFEND\nP12", result);
        Assert.Contains("K4M100Z7", result);
        Assert.Contains("MOV U3E1\\G5", result);
        var lines = InstructionList.Parse(text);
        var table = new DeviceTable(new() { Body = text, Variables = added });
        table.Update(PlcSeries.IqR);
        Assert.All(table.Rows, r => Assert.Equal("", r.Error));
        Assert.Equal(body, InstructionList.ToText(TemplateEngine.Apply(lines, new Dictionary<string, string>(), PlcSeries.IqR, table.Devices)).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Old_templates_and_samples_have_no_fixed_devices()
    {
        var old = new LadderTemplate { Name = "旧", Body = "LD {入力}\nMOV K1 D2000", Variables = [new() { Name = "入力", Default = "X0" }] };
        TemplateEngine.MakeAllVariable(old, PlcSeries.IqR);
        Assert.Equal("LD {入力}\nMOV K1 D(n)", old.Body.ReplaceLineEndings("\n"));
        Assert.Equal(["入力", "n"], old.Variables.Select(v => v.Name));
        // 以前の版で登録したもの。入力してあった初期値と説明は残す
        var named = new LadderTemplate
        {
            Name = "前の版", Body = "LD {X0}\nOR M(n+1)\nOUT {T0} {K50}\nLD {T0}\nOUT {X0+1}\nCALL P(P5)\nP(P5)\nMOV {U3\\G1} {D0}.5",
            Variables = [new() { Name = "X0", Default = "X2F", Comment = "起動" }, new() { Name = "n", Default = "100" }, new() { Name = "T0", Default = "T0" },
                new() { Name = "K50", Default = "K50" }, new() { Name = "P5", Default = "5" }, new() { Name = "U3\\G1", Default = "U3\\G1" }, new() { Name = "D0", Default = "D0" }],
        };
        string Fill(LadderTemplate t) => Apply(t.Body, PlcSeries.IqR, t.Variables.Select(v => (v.Name, v.Default)).ToArray());
        var before = Fill(named);
        TemplateEngine.MakeAllVariable(named, PlcSeries.IqR);
        Assert.Equal("LD X(m)\nOR M(n+1)\nOUT T(k) K(j)\nLD T(k)\nOUT X(m+1)\nCALL P(p)\nP(p)\nMOV {q} D(r).5", named.Body.ReplaceLineEndings("\n"));
        Assert.Equal(before, Fill(named));
        Assert.Equal(("m", "2F", "起動"), (named.Variables[0].Name, named.Variables[0].Default, named.Variables[0].Comment));
        foreach (var s in SampleTemplates.All())
            Assert.Empty(TemplateEngine.DevicesToVariables(s.Body, PlcSeries.IqR, false).Added);
    }

    private static string Apply(string body, PlcSeries series, params (string, string)[] values) =>
        InstructionList.ToText(TemplateEngine.Apply(InstructionList.Parse(body),
            values.ToDictionary(v => v.Item1, v => v.Item2), series)).ReplaceLineEndings("\n");

    [Fact]
    public void Number_variable_drives_many_devices()
    {
        const string body = "LD M(n)\nANI m(n+1)\nMOV K4M(n + 16) D(n-1)\nOUT T(n) K(k)\nOUT Y(n)";
        Assert.Equal(["n", "k"], TemplateEngine.FindVariables(body));
        Assert.Empty(TemplateEngine.FindProblems(body));
        Assert.Equal("LD M10\nANI M11\nMOV K4M26 D9\nOUT T10 K50\nOUT Y10", Apply(body, PlcSeries.IqF, ("n", "10"), ("k", "50")));
        Assert.Equal("OUT X20", Apply("OUT X(n+1)", PlcSeries.IqF, ("n", "17")));
        Assert.Equal("OUT W0B", Apply("OUT W(n+1)", PlcSeries.IqF, ("n", "A")));
        Assert.Equal("OUT D5Z1", Apply("OUT D(n)Z1", PlcSeries.IqF, ("n", "5")));
    }

    [Fact]
    public void Parentheses_in_comments_are_not_variables()
    {
        const string body = ";ランプ P(点灯) M(n)\nLD M(n) ;D(予備)\nLD$= D0 \"M(x)\"\nOUT Y0";
        Assert.DoesNotContain("点灯", TemplateEngine.FindVariables(body));
        Assert.DoesNotContain("予備", TemplateEngine.FindVariables(body));
        Assert.StartsWith(";ランプ P(点灯) M5\nLD M5 ;D(予備)", Apply(body, PlcSeries.IqF, ("n", "5")));
        Assert.Empty(TemplateEngine.FindProblems(body.Replace("\"M(x)\"", "D1")));
        Assert.Single(TemplateEngine.FindProblems("LD M(n\nOUT Y0"));
        Assert.Single(TemplateEngine.FindProblems("LD M(n+a)\nOUT Y0"));
    }

    [Fact]
    public void Rename_keeps_offsets() =>
        Assert.Equal("LD M(先頭+1)\nOUT {先頭}", TemplateEngine.Rename("LD M(n+1)\nOUT {n}", "n", "先頭"));

    [Fact]
    public void Near_devices_share_a_base_number()
    {
        const string body = "LD X0\nAND M100\nOUT M102\nLD M101\nOUT T5 K10\nLD T6\nMOV D0 D500\nOUT W1F\nOUT W2A\nOUT Y1";
        var (text, added) = TemplateEngine.DevicesToVariables(body, PlcSeries.IqF, false, group: true);
        Assert.Contains("AND M(m)", text);
        Assert.Contains("OUT M(m+2)", text);
        Assert.Contains("OUT W(q+11)", text);
        Assert.Contains("MOV D(j) D(p)", text);
        Assert.Contains("LD X(n)", text);
        Assert.Equal(["n", "m", "k", "j", "p", "q", "r"], added.Select(v => v.Name));
        Assert.Equal(body, Apply(text, PlcSeries.IqF, added.Select(v => (v.Name, v.Default)).ToArray()));
    }

    // 飛び地: 離れた番号は別の変数になり、それぞれ1回だけ入力する
    [Fact]
    public void Distant_groups_get_their_own_variable()
    {
        const string body = "LD M100\nAND M101\nOUT M500\nLD M501\nOUT D10\nLD D11\nOUT M2000";
        var (text, added) = TemplateEngine.DevicesToVariables(body, PlcSeries.IqR, false, group: true);
        Assert.Equal("LD M(n)\nAND M(n+1)\nOUT M(m)\nLD M(m+1)\nOUT D(k)\nLD D(k+1)\nOUT M(j)", text.ReplaceLineEndings("\n"));
        Assert.Equal("LD M0\nAND M1\nOUT M70\nLD M71\nOUT D5\nLD D6\nOUT M9",
            Apply(text, PlcSeries.IqR, ("n", "0"), ("m", "70"), ("k", "5"), ("j", "9")));
    }

    // n から決まる番号の一部だけを、別の番号にできる
    [Fact]
    public void Derived_numbers_can_be_overridden()
    {
        var lines = InstructionList.Parse("LD M(n)\nOR M(n + 1)\nOUT m(n+1)\nMOV D(n) K4M(n+2)\nSET {工程+1}\nLD M(n+1).5");
        Assert.Equal(["D(n)", "M(n)", "M(n+1)", "M(n+2)"], TemplateEngine.PartsOf(lines, "n").Select(p => p.Key));
        var values = new Dictionary<string, string> { ["n"] = "500", ["工程"] = "M10" };
        var overrides = new Dictionary<string, string> { ["M(n+1)"] = "M700", ["{工程+1}"] = "L5" };
        Assert.Equal("LD M500\nOR M700\nOUT M700\nMOV D500 K4M502\nSET L5\nLD M700.5",
            InstructionList.ToText(TemplateEngine.Apply(lines, values, PlcSeries.IqR, overrides)).ReplaceLineEndings("\n"));
        Assert.Null(TemplateEngine.FindPartError("510", "M501", PlcSeries.IqR, out var device));
        Assert.Equal("M510", device);
        Assert.Null(TemplateEngine.FindPartError("l5", "M501", PlcSeries.IqR, out device));
        Assert.Equal("L5", device);
        Assert.NotNull(TemplateEngine.FindPartError("M5A", "M501", PlcSeries.IqR, out _));
        Assert.NotNull(TemplateEngine.FindPartError("19", "X17", PlcSeries.IqF, out _));
    }

    [Fact]
    public void Problems_are_reported()
    {
        Assert.Empty(TemplateEngine.FindProblems("LD {a+1}\nOUT Y0"));
        Assert.Single(TemplateEngine.FindProblems("LD {a b\nOUT Y0"));
        Assert.Single(TemplateEngine.FindProblems(";だけ"));
        Assert.Single(TemplateEngine.FindProblems("LD X0\nY5"));
        Assert.Single(TemplateEngine.FindProblems("LD X0 X1\nOUT Y0"));
        Assert.Single(TemplateEngine.FindProblems("LD\nOUT Y0"));
        Assert.Empty(TemplateEngine.FindProblems("P0\nLD X0\nSET Y0\nRET\nFEND\nDI\nEI"));
    }

    [Fact]
    public void Samples_are_complete()
    {
        foreach (var t in SampleTemplates.All())
        {
            Assert.Empty(TemplateEngine.FindProblems(t.Body));
            Assert.Equal(TemplateEngine.FindVariables(t.Body).Order(), t.Variables.Select(v => v.Name).Order());
            var raw = InstructionList.Parse(t.Body);
            foreach (var series in Enum.GetValues<PlcSeries>())
            {
                Assert.All(t.Variables, v => Assert.Null(Device.FindError(v.Default, series, out _)));
                var done = TemplateEngine.Apply(raw, t.Variables.ToDictionary(v => v.Name, v => v.Default), series);
                Assert.DoesNotContain("{", InstructionList.ToText(done));
                Assert.Equal(0, LadderDiagram.Create(raw, done).ErrorCount);
            }
        }
    }

    [Theory]
    [InlineData("LD X0\nOR Y0\nANI X1\nOUT Y0", 2, 1)]                                   // 自己保持
    [InlineData("LD X0\nAND X1\nLD X2\nAND X3\nORB\nOUT Y0", 2, 1)]                       // ブロックOR
    [InlineData("LD X0\nLD X1\nOR X2\nANB\nOUT Y0", 2, 1)]                                // ブロックAND
    [InlineData("LD X0\nOUT Y0\nAND X1\nOUT Y1", 2, 2)]                                   // 縦続出力
    [InlineData("LD X0\nMPS\nAND X1\nOUT Y0\nMRD\nAND X2\nOUT Y1\nMPP\nOUT Y2", 3, 3)]    // 分岐
    [InlineData("LD X0\nMPS\nLD X1\nOR X2\nANB\nOUT Y0\nMPP\nOUT Y1", 3, 2)]              // 分岐内のブロック
    [InlineData("LD X0\nOUT Y0\nLD X1\nOUT Y1", 2, 2)]                                    // 2回路
    public void Diagram_layout(string body, double height, int outputs)
    {
        var d = Diagram(body);
        Assert.Equal(0, d.ErrorCount);
        Assert.Equal(height, d.Height);
        Assert.Equal(outputs, d.Shapes.Count(s => s.Kind == ShapeKind.Coil));
    }

    [Theory]
    [InlineData("AND X0\nOUT Y0")]
    [InlineData("LD X0\nLD X1\nOUT Y0")]
    [InlineData("LD X0")]
    [InlineData("LD X0\nMPS\nOUT Y0")]
    [InlineData("LD X0\nMPP\nOUT Y0")]
    [InlineData("ORB")]
    public void Diagram_flags_broken_circuits(string body) => Assert.Equal(1, Diagram(body).ErrorCount);

    [Fact]
    public void Store_round_trip()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new TemplateStore(dir);
            var all = store.LoadAll(out var failed);
            Assert.Empty(all); // 見本は入れない
            Assert.Empty(failed);

            store.Save(new() { Name = "試験", Body = "LD {a}", Variables = [new() { Name = "a", Default = "X0" }] });
            File.WriteAllText(Path.Combine(store.TemplateFolder, "broken.json"), "{");
            var one = Assert.Single(store.LoadAll(out failed));
            Assert.Equal("X0", one.Variables[0].Default);
            Assert.Equal(["broken.json"], failed);

            store.SaveSettings(new() { Series = PlcSeries.IqR });
            Assert.Equal("RCPU R08", store.LoadSettings().EffectiveModuleInfo);
            Assert.True(File.Exists(store.WriteOutput("a/b:c", "x", DateTime.Now)));
        }
        finally { Directory.Delete(dir, true); }
    }
}
