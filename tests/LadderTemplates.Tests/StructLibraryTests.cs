using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class StructLibraryTests
{
    private static StructDefinition Def(string name, params (string Name, string Type, string Comment)[] members) =>
        new() { Name = name, Members = members.Select(m => new LabelDefinition { Name = m.Name, DataType = m.Type, Comment = m.Comment }).ToList() };
    private static LadderTemplate T(string name, params StructDefinition[] structs) => new() { Name = name, Structs = [.. structs] };

    private static readonly StructDefinition A = Def("Cyl", ("Open", "ビット", "開")), B = Def("Cyl", ("Open", "ビット", "開指令"), ("Pos", "ワード", ""));

    [Fact]
    public void 中身が同じなら分かれていない()
    {
        Assert.Empty(StructLibrary.Conflicts([T("1", A), T("2", A.Copy()), T("3", Def("Cyl"))]));
        var c = Assert.Single(StructLibrary.Conflicts([T("1", B), T("2", A), T("3", A.Copy())]));
        Assert.Equal(["2", "3"], c.Versions[0].Users.Select(t => t.Name));
        Assert.Empty(StructLibrary.Conflicts([T("1", B), T("2", A)], ["Other"]));
    }

    [Fact]
    public void 要素のコメントと順番の違いも見つける()
    {
        var x = Def("S", ("A", "ビット(0..1)", ""), ("B", "ビット", ""));
        var y = x.Copy();
        y.Members[0].SetElement(1, "右");
        Assert.Single(StructLibrary.Conflicts([T("1", x), T("2", y)]));
        Assert.Contains("A: 要素のコメント", StructLibrary.Difference(x, y));
        var z = x.Copy();
        z.Members.Reverse();
        Assert.Equal("メンバの順番", StructLibrary.Difference(x, z));
        Assert.Equal("増えるメンバ: Pos\nOpen: コメント 「開」 → 「開指令」", StructLibrary.Difference(A, B));
    }

    [Fact]
    public void 選んだ定義を使うものだけを変え_中の構造体も入れる()
    {
        var outer = Def("Cyl", ("Axis", "Axis(0..1)", ""));
        var axis = Def("Axis", ("Pos", "ワード", ""));
        LadderTemplate one = T("1", outer, axis), two = T("2", A), three = T("3", Def("Other", ("X", "ビット", "")));
        var changed = StructLibrary.Apply([one, two, three], [outer]);
        Assert.Equal(["2"], changed.Select(t => t.Name));
        Assert.Equal(["Cyl", "Axis"], two.Structs.Select(s => s.Name));
        Assert.Empty(StructLibrary.Conflicts([one, two, three]));
        two.Structs[0].Members[0].Name = "Changed"; // 複製なので、ほかへは響かない
        Assert.Equal("Axis", one.Structs[0].Members[0].Name);
    }

    [Fact]
    public void 定義から入ったコメントだけを合わせる()
    {
        var t = T("1", A);
        t.Labels.Add(new() { Name = "Cyl1", DataType = "Cyl" });
        t.Labels.Add(new() { Name = "Arr", DataType = "Cyl(0..3)" });
        t.Variables = [new() { Name = "n", Default = "Cyl1" }, new() { Name = "m", Default = "Arr[2]" }, new() { Name = "k", Default = "M1" }];
        t.Comments = new() { ["{n}.Open"] = "開", ["{m}.Open"] = "独自", ["{n}"] = "開", ["M(k)"] = "開" };
        StructLibrary.Apply([t], [B]);
        Assert.Equal("開指令", t.Comments["{n}.Open"]);
        Assert.Equal("独自", t.Comments["{m}.Open"]);
        Assert.Equal("開", t.Comments["{n}"]);
        Assert.Equal("開", t.Comments["M(k)"]);
    }

    [Fact]
    public void 名前だけの構造体は登録済みで埋める()
    {
        var t = T("1", Def("Cyl"));
        StructLibrary.Link(t, StructLibrary.All([T("2", A), t]));
        Assert.Equal("Open", Assert.Single(t.Structs[0].Members).Name);
    }

    [Fact]
    public void 控えは一覧に混ざらない()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TemplateStore(root);
            var t = T("1", A);
            store.Save(t);
            var now = new DateTime(2027, 1, 1, 9, 0, 0);
            var folder = store.Backup([t, T("未保存")], now)!;
            Assert.NotEqual(folder, store.Backup([t], now));
            Assert.Equal(File.ReadAllText(Path.Combine(store.TemplateFolder, t.Id + ".json")), File.ReadAllText(Assert.Single(Directory.GetFiles(folder))));
            Assert.Single(store.LoadAll(out _));
            Assert.Null(store.Backup([T("未保存")], now));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void 参考URLは複製と書き出しに入り_Webのページだけを開ける()
    {
        var t = T("1");
        t.Links = ReferenceLink.Split("https://example.com/a?b=1\r\n\r\n http://example.com \nhttp://example.com");
        Assert.Equal(["https://example.com/a?b=1", "http://example.com"], t.Links);
        Assert.Equal(t.Links, t.Copy("x").Links);
        var (read, _) = TemplateExchange.Read(TemplateExchange.Export([t], PlcSeries.IqR));
        Assert.Equal(t.Links, read[0].Links);
        Assert.Equal(ImportState.Same, TemplateExchange.Compare(read, [t])[0].State);
        read[0].Links.Clear();
        Assert.Equal(ImportState.Conflict, TemplateExchange.Compare(read, [t])[0].State);
        foreach (var bad in new[] { "file:///C:/a.exe", "C:\\a.exe", "javascript:alert(1)", "www.example.com", "\\\\server\\a", "https://" }) Assert.Null(ReferenceLink.Parse(bad));
        Assert.NotNull(ReferenceLink.Parse("https://例え.jp/資料"));
    }

    [Fact]
    public void 書き出したファイルに構造体が入る()
    {
        var (read, _) = TemplateExchange.Read(TemplateExchange.Export([T("1", A)], PlcSeries.IqR));
        Assert.Equal(StructLibrary.Key(A), StructLibrary.Key(read[0].Structs[0]));
    }
}
