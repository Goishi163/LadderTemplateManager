using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class LabelElementTests
{
    [Theory]
    [InlineData("ビット(0..7)", 0, 8)]
    [InlineData("ワード[符号付き](1..3)", 1, 3)]
    [InlineData("文字列(32)(-1..0)", -1, 2)]
    [InlineData("ビット(0..5000)", 0, 1024)]
    public void Finds_the_range_of_an_array(string type, int first, int count) => Assert.Equal((first, count), LabelElements.RangeOf(type));

    [Theory]
    [InlineData("ビット")]
    [InlineData("文字列(32)")]
    [InlineData("ビット(0..MAX)")]
    [InlineData("ビット(0..1, 0..2)")]
    [InlineData("ビット(5..2)")]
    public void Other_types_have_no_elements(string type) => Assert.Null(LabelElements.RangeOf(type));

    [Fact]
    public void Reads_the_comments_copied_with_the_rows()
    {
        // 1.130 のラベルの画面で3行をコピーしたデータの先頭。後ろには、使われていない前のデータが残る
        var data = Convert.FromHexString("030000000002000000010000000E000000FFFEFF013000FF000000FFFEFF048189207D30006A75010000000E000000FFFEFF013100FF000000FFFEFF048189207D31006A75"
            + "0001000000020000000E000000FFFEFF013000FF000000FFFEFF07B730EA30F330C030A47F30006A750000000000C89928");
        var rows = LabelElements.ParseRows(data)!;
        Assert.Equal(["0要素0番", "1要素1番"], rows[0].Select(p => p.Key + p.Value));
        Assert.Equal(["0シリンダ群0番"], rows[1].Select(p => p.Key + p.Value));
        Assert.Empty(rows[2]);
        for (var i = 0; i < 105; i++) Assert.Null(LabelElements.ParseRows(data[..i]));
        Assert.Null(LabelElements.ParseRows([1, 0, 0, 0, 9, 9, 9, 9, 9, 9]));
    }

    [Fact]
    public void Writes_what_the_label_comment_window_copies()
    {
        // 1.130 の「ラベルコメント」ウィンドウで、2つのコメントと空の1行をコピーしたデータと同じになる
        Assert.Equal("0300000001000000FFFEFF048189207D30006A75FFFEFF048189207D31006A75FFFEFF00", Convert.ToHexString(LabelElements.ToClip(["要素0番", "要素1番", ""])));
        Assert.Equal([255, 0x2C, 1], LabelElements.ToClip([new('あ', 300)])[11..14]);
        var label = new LabelDefinition { Name = "Data", DataType = "ビット(1..5)" };
        Assert.Empty(LabelElements.Comments(label));
        label.SetElement(3, "三");
        label.SetElement(9, "範囲の外");
        Assert.Equal(["", "", "三"], LabelElements.Comments(label));
    }

    [Fact]
    public void Tells_an_element_table_from_a_label_table()
    {
        Assert.Equal([("配列1", 0, "要素0番"), ("配列1", 2, "")], LabelElements.ParseText("配列1\t全体\r\n配列1[0]\t要素0番\r\n配列1[2]\t\r\n")!);
        Assert.Null(LabelElements.ParseText("配列1\tビット(0..7)\t全体\r\n"));
        Assert.Null(LabelElements.ParseText("配列1\t全体\r\n"));
    }

    [Fact]
    public void Old_files_do_not_change()
    {
        var label = new LabelDefinition { Name = "Data" };
        Assert.DoesNotContain("Elements", System.Text.Json.JsonSerializer.Serialize(label));
        label.SetElement(1, "一");
        var copy = label.Copy();
        copy.SetElement(1, "");
        Assert.Equal((null, "一"), (copy.Elements, label.GetElement(1)));
        Assert.Equal("一", System.Text.Json.JsonSerializer.Deserialize<LabelDefinition>(System.Text.Json.JsonSerializer.Serialize(label))!.GetElement(1));
        // 文字だけの表を貼り付け直しても、要素のコメントは消えない
        List<LabelDefinition> labels = [label];
        LabelTable.Merge(labels, LabelTable.Parse("Data\tビット(0..7)\tVAR\t\t\t全体"));
        Assert.Equal(("全体", "一"), (labels[0].Comment, labels[0].GetElement(1)));
    }
}
