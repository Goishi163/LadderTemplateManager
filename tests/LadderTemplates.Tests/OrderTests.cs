using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class OrderTests
{
    private static LadderTemplate Make(string id, string category = "") => new() { Id = id, Name = id, Category = category, Body = "LD X(n)", Variables = [new() { Name = "n", Default = "0" }] };

    [Fact]
    public void New_items_go_to_the_end()
    {
        Assert.Equal(["a", "b", "c"], TemplateOrder.Sort(["a", "b", "c"], k => k, null));
        Assert.Equal(["c", "a", "b", "d"], TemplateOrder.Sort(["a", "b", "c", "d"], k => k, ["c", "消えた", "a"]));
    }

    [Fact]
    public void The_order_is_kept_next_to_the_templates()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new TemplateStore(dir);
            store.Save(Make("a"));
            Assert.Empty(store.LoadOrder().Groups);
            var order = new TemplateOrder();
            order.Set("", true, ["搬送", "加工"]);
            order.Set("搬送/コンベア", false, ["b", "a"]);
            store.SaveOrder(order);
            Assert.Single(store.LoadAll(out var failed)); // テンプレートとしては読まない
            Assert.Empty(failed);
            var to = Path.Combine(dir, "to");
            Directory.CreateDirectory(to);
            Assert.Equal(1, TemplateLocation.CopyMissing(store.TemplateFolder, to));
            store.UseFolder(to);
            var back = store.LoadOrder();
            Assert.Equal(["搬送", "加工"], back.Find("")!.Categories);
            Assert.Equal(["b", "a"], back.Find("搬送/コンベア")!.Templates);
            back.Set("", true, []);
            Assert.Null(back.Find(""));
            foreach (var broken in new[] { "", "{", "null", "{\"Groups\":null}", "{\"Groups\":{\"a\":null,\"b\":{\"Templates\":[null]}}}" })
            {
                File.WriteAllText(Path.Combine(to, TemplateStore.OrderFile), broken);
                Assert.Empty(store.LoadOrder().Groups);
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_order_travels_with_an_export_but_never_moves_what_was_there()
    {
        LadderTemplate a = Make("a", "搬送"), b = Make("b", "搬送"), c = Make("c", "加工"), d = Make("d", "搬送");
        var mine = new TemplateOrder();
        mine.Set("", true, ["搬送", "加工"]);
        mine.Set("搬送", false, ["d", "b", "a"]);
        var file = TemplateExchange.Export([a, b, c], PlcSeries.IqR, mine.For([a, b, c]));
        Assert.Equal(3, TemplateExchange.Read(file).Templates.Count);
        var order = TemplateExchange.ReadOrder(file);
        Assert.Equal(["b", "a"], order.Find("搬送")!.Templates); // 書き出さないものは入れない
        Assert.Empty(TemplateExchange.ReadOrder(TemplateExchange.Export([a], PlcSeries.IqR)).Groups);

        // 何もない PC では、同じ順になる。Id が変わっても対応する
        LadderTemplate a2 = Make("a2", "搬送");
        var ids = new Dictionary<string, string> { ["a"] = "a2", ["b"] = "b", ["c"] = "c" };
        var empty = new TemplateOrder();
        Assert.True(empty.Merge(order, ids, [a2, b, c]));
        Assert.Equal(["搬送", "加工"], empty.Find("")!.Categories);
        Assert.Equal(["b", "a2"], empty.Find("搬送")!.Templates);

        // 前からあるものと混ざる所と、並べ替えてある所は変えない
        var mixed = new TemplateOrder();
        mixed.Set("", true, ["加工"]);
        Assert.False(mixed.Merge(order, ids, [a2, b, c, Make("前からある", "搬送")]));
        Assert.Equal(["加工"], mixed.Find("")!.Categories);
        Assert.Null(mixed.Find("搬送"));
    }
}
