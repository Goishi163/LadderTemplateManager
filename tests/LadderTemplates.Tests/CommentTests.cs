using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class CommentTests
{
    private static readonly (string, string)[] Rows = [("X0", "X(n)"), ("M100", "M(m)"), ("M101", "M(m+1)"), ("D2000", "D(k)")];

    [Fact]
    public void Excel_text_round_trips()
    {
        (string, string)[] rows = [("X0", "起動\"A\""), ("M100", ""), ("D0", "a\nb"), ("D1", "普通")];
        var text = CommentTable.ToExcel(rows.Select(r => new[] { r.Item1, r.Item2 }));
        Assert.Equal(rows, CommentTable.Parse(text).Select(r => (r[0], r[1])));
        Assert.EndsWith("D1\t普通\r\n", text);
        // Excel は、改行もタブもないセルの " をそのまま出す
        Assert.Equal([["\"A\"起動", "x"], ["\"b"]], CommentTable.Parse("\"A\"起動\tx\r\n\"b\r\n"));
        Assert.Equal([["a"], [""], ["b"]], CommentTable.Parse("a\r\n\r\nb"));
    }

    private static readonly string[] Headers = ["変数", "デバイス", "コメント"];
    private static (List<(int, int, string)> Cells, int Skipped) Plan(int row, int column, string text) =>
        SheetPaste.Plan(Rows.Select(r => new[] { r.Item2, r.Item1 }).ToList(), Headers, [true, false, false], row, column, text, PlcSeries.IqR);

    [Fact]
    public void Paste_goes_down_and_right_from_the_selected_cell()
    {
        Assert.Equal([(1, 1, "M500"), (1, 2, "運転"), (2, 1, "M510"), (2, 2, "上 下")], Plan(1, 1, "M500\t運転\r\nM510\t\"上\n下\"\r\n").Cells);
        // 書き換えられない列を選んでいたら、次の列から入れる
        Assert.Equal([(0, 1, "X20"), (1, 1, "M500")], Plan(0, 0, "X20\r\nM500").Cells);
        var (cells, skipped) = Plan(3, 2, "a\r\nb");
        Assert.Equal([(3, 2, "a")], cells);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void Copied_table_goes_back_to_the_same_rows()
    {
        var (cells, skipped) = Plan(3, 2, "変数\tデバイス\tコメント\r\nM(m+1)\tM510\t工程2\r\nX(n)\tX20\t起動\r\nM(z)\tM1\tなし\r\n");
        Assert.Equal([(2, 1, "M510"), (2, 2, "工程2"), (0, 1, "X20"), (0, 2, "起動")], cells);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void Comment_list_is_matched_by_device_when_pasted_on_the_comment_column()
    {
        var (cells, skipped) = Plan(0, 2, "デバイス\tコメント\r\nd2000\t現在値\r\nX000\t起動\r\nM999\tなし\r\n");
        Assert.Equal([(3, 2, "現在値"), (0, 2, "起動")], cells);
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void Placeholders_are_replaced_together()
    {
        Assert.Equal(["○○", "△△"], CommentText.FindPlaceholders(["○○指令", "△△の〇〇", "◯◯", "a×b"]));
        (string, string)[] pairs = [("○○", "動作"), ("△△", "○○側"), ("□", "")];
        Assert.Equal("動作指令", CommentText.Replace("○○指令", pairs));
        Assert.Equal("○○側の動作□", CommentText.Replace("△△の〇◯□", pairs));
        Assert.Equal("搬送(1)", CommentText.Replace("(仮)(1)", [("(仮)", "搬送")]));
        // 見本のコメントは、すべて表に出る書き方と合っている
        foreach (var s in SampleTemplates.All())
        {
            Assert.NotEmpty(s.Comments);
            Assert.All(TemplateEngine.FindVariables(s.Body), n => Assert.Matches("^[a-z]$", n));
            Assert.DoesNotContain("{", s.Body);
            Assert.Empty(s.Comments.Keys.Except(TemplateEngine.CommentKeys(InstructionList.Parse(s.Body))));
        }
    }

    [Fact]
    public void Devices_that_can_have_comments_are_listed()
    {
        var lines = InstructionList.Parse("LD {起動}\nMOV K4M(n + 1)Z(m) D(k).5\nOUT T(t) K(v)\nMC N(a) M(n)\nMOV K1 D9\n$MOV \"M(x)\" D(k)");
        Assert.Equal(["{起動}", "M(n+1)", "Z(m)", "D(k).5", "T(t)", "M(n)", "D9", "D(k)"], TemplateEngine.CommentKeys(lines));
        Assert.False(TemplateEngine.IsCommentable("K50"));
        Assert.False(TemplateEngine.IsCommentable("U0"));
        Assert.True(TemplateEngine.IsCommentable("U3E0\\G100"));
    }

    [Fact]
    public void Devices_are_grouped_by_kind()
    {
        Assert.Equal(["X 入力", "Y 出力", "M 内部リレー", "T タイマ", "D データレジスタ", "SM・SB 特殊リレー", "ラベル", "ユニット・リンク直接", "定数", "その他"],
            new[] { "ラベル", "D0:U", "K50", "U3E0\\G1", "SM400", "D2000.5", "TN0", "#M5", "Y1F", "X0A" }.Select(DeviceGroup.Of).OrderBy(g => g.Order).Select(g => g.Label));
        var lines = InstructionList.Parse("LD {a}\nOUT M(n)\nMOV K(v) D(n)\nOUT T(t) K5");
        Assert.Equal(["X 入力", "番号を共用", "定数", "T タイマ"],
            new[] { ("a", "X5"), ("n", "0"), ("v", "1"), ("t", "0") }.Select(p => DeviceGroup.Of(lines, p.Item1, p.Item2).Label));
    }

    [Fact]
    public void Statements_are_split_and_joined_by_circuit()
    {
        const string body = ";運転\n;○○側\nLD X0\nOR Y0\nOUT Y0\nLD X1\nMPS\nAND X2\nOUT Y1\nMPP\nOUT Y2\n;停止\nP0\nLD X3\nRST Y0\n;終わり";
        var lines = InstructionList.Parse(body);
        var circuits = Circuit.Split(lines);
        Assert.Equal([2, 0, 1, 1], circuits.Select(c => c.Statements.Count));
        Assert.Equal([3, 6, 3, 0], circuits.Select(c => c.Lines.Count));
        Assert.Equal(body, InstructionList.ToText(Circuit.Join(circuits)).ReplaceLineEndings("\n"));
        circuits[1] = circuits[1] with { Statements = ["分岐 "] };
        circuits[2] = circuits[2] with { Statements = [""] };
        var text = InstructionList.ToText(Circuit.Join(circuits)).ReplaceLineEndings("\n");
        Assert.Contains("OUT Y0\n;分岐\nLD X1", text);
        Assert.Contains("OUT Y2\nP0", text);
        // CSV にも行間ステートメントとして出る
        Assert.Contains("\"分岐\"\t\"\"", GxWorks3Csv.Build("t", "RCPU R08", Circuit.Join(circuits)));
    }
}
