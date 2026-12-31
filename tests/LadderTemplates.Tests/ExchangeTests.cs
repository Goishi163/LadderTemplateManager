using System.Text;
using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class ExchangeTests
{
    private static LadderTemplate Make(string name = "起動回路") => new()
    {
        Name = name, Category = "基本", Description = "説明", Body = ";○○起動\nLD X(n)\nOUT M(m+1)",
        Variables = [new() { Name = "n", Default = "1F" }, new() { Name = "m", Default = "500", Comment = "先頭" }],
        Comments = new() { ["X(n)"] = "○○起動PB" }, Clip = [new() { Name = "cells", Data = [1, 2, 255] }],
    };

    [Fact]
    public void Untouched_samples_are_removed_and_others_are_kept()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new TemplateStore(dir);
            foreach (var t in SampleTemplates.All()) store.Save(t);
            store.RemoveSamples();
            Assert.Empty(store.LoadAll(out _));

            // 最初の版が保存した形 (変数名が日本語で、コメントがない)
            LadderTemplate First() => new()
            {
                Id = "sample-self-hold", Name = "自己保持", Category = "基本回路", Description = "起動ボタンでONし、停止ボタンを押すまでONを保ちます。",
                Body = ";自己保持\nLD {起動}\nOR {出力}\nANI {停止}\nOUT {出力}",
                Variables = [new() { Name = "起動", Comment = "起動ボタン(a接点)", Default = "X0" }, new() { Name = "停止", Comment = "停止ボタン(押すとON)", Default = "X1" },
                    new() { Name = "出力", Comment = "保持する出力", Default = "Y0" }],
            };
            Assert.True(SampleTemplates.IsUntouched(First()));

            Action<LadderTemplate>[] edits =
            [
                t => t.Name = "搬送の自己保持", t => t.Body += "\nOUT M0", t => t.Variables[0].Default = "X30", t => t.Comments["{起動}"] = "起動", t => t.Id = "abc",
            ];
            foreach (var edit in edits)
            {
                var t = First();
                edit(t);
                Assert.False(SampleTemplates.IsUntouched(t));
                store.Save(t);
                store.RemoveSamples();
                store.Delete(Assert.Single(store.LoadAll(out _)));
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Everything_survives_export_and_import()
    {
        var t = Make();
        var (list, series) = TemplateExchange.Read(TemplateExchange.Export([t], PlcSeries.IqF));
        Assert.Equal(PlcSeries.IqF, series);
        var back = Assert.Single(list);
        Assert.Equal((t.Id, t.Body, "1F", "○○起動PB"), (back.Id, back.Body, back.Variables[0].Default, back.Comments["X(n)"]));
        Assert.Equal(t.Clip![0].Data, back.Clip![0].Data);
        Assert.Equal(ImportState.Same, TemplateExchange.Compare(list, [t])[0].State);
    }

    [Fact]
    public void The_same_title_can_exist_with_and_without_FB()
    {
        LadderTemplate plain = Make(), fb = Make(), edited = Make();
        fb.UsesFbs = true;
        edited.UsesFbs = true;
        edited.Id = plain.Id;
        var items = TemplateExchange.Compare([fb, edited], [plain]);
        Assert.Equal([ImportState.New, ImportState.Variant], items.Select(i => i.State));
        // 両方ある所へは、使うものが同じ方と比べる
        var changed = fb.Copy("x"); changed.Body += "\nOUT Y0";
        var item = TemplateExchange.Compare([changed], [plain, fb])[0];
        Assert.Equal((ImportState.Conflict, fb), (item.State, item.Current));
        Assert.All(TemplateExchange.Compare([fb, plain], [plain, fb]), i => Assert.Equal(ImportState.Same, i.State));
        Assert.Equal(fb.Name + " (FB)", fb.FullName);
        Assert.Equal(plain.Name, plain.FullName);
    }

    [Fact]
    public void Structs_always_need_labels()
    {
        LadderTemplate Old() { var t = Make(); (t.UsesLabels, t.UsesStructs) = (false, true); return t; }
        LadderTemplate mine = Old(), both = Make(), labels = Make();
        (both.UsesLabels, both.UsesStructs, labels.UsesLabels) = (true, true, true);
        foreach (var t in new[] { mine, both, labels }) t.InferUses();
        Assert.Equal(["ラベル", "構造体"], mine.Uses);
        Assert.Equal(["ラベル"], labels.Uses);
        // 以前の版で書き出したファイルでも、同じものは読み込まない
        var file = Old(); file.InferUses();
        Assert.Equal(ImportState.Same, TemplateExchange.Compare([file], [mine])[0].State);
        // 同じ名前が2つになっても、Id が同じ方と比べる。中身が違えば、黙って上書きしない
        var changed = both.Copy(both.Id); changed.Body += "\nOUT Y0";
        var item = TemplateExchange.Compare([changed], [mine, both])[0];
        Assert.Equal((ImportState.Conflict, both), (item.State, item.Current));
        // ラベルだけの版とは、別のテンプレートのまま
        Assert.Equal(ImportState.New, TemplateExchange.Compare([both], [labels])[0].State);
    }

    [Fact]
    public void Conflicts_are_found_by_id_and_by_name()
    {
        LadderTemplate mine = Make(), other = Make("別の回路");
        var renamed = Make("名前を変えた"); renamed.Id = mine.Id;
        var changed = Make(); changed.Body += "\nOUT Y0";
        var items = TemplateExchange.Compare([renamed, changed, Make("新しい回路")], [mine, other]);
        Assert.Equal([ImportState.Conflict, ImportState.Conflict, ImportState.New], items.Select(i => i.State));
        Assert.All(items.Take(2), i => Assert.Same(mine, i.Current));
        Assert.Equal("起動回路 (3)", TemplateExchange.UniqueName("起動回路", ["起動回路", "起動回路 (2)"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"Name\":\"a\",\"Body\":\"LD X0\"}")]
    [InlineData("{\"Format\":\"LadderTemplates\",\"Version\":2,\"Templates\":[]}")]
    [InlineData("{\"Format\":\"LadderTemplates\",\"Version\":1,\"Templates\":[null]}")]
    [InlineData("{\"Format\":\"LadderTemplates\",\"Version\":1,\"Templates\":[{\"Name\":\"a\",\"Body\":null}]}")]
    public void Broken_files_are_refused(string text) =>
        Assert.Throws<LadderFormatException>(() => TemplateExchange.Read(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Ids_cannot_point_outside_the_folder()
    {
        LadderTemplate a = Make(), b = Make(), c = Make();
        a.Id = "../../evil"; c.Id = b.Id;
        var (list, _) = TemplateExchange.Read(TemplateExchange.Export([a, b, c], PlcSeries.IqR));
        Assert.All(list, t => Assert.Matches("^[A-Za-z0-9]+$", t.Id));
        Assert.Equal(3, list.Select(t => t.Id).Distinct().Count());
    }
}
