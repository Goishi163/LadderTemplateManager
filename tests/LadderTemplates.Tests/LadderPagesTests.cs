using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class LadderPagesTests
{
    private static LadderDiagram Diagram(string text)
    {
        var lines = InstructionList.Parse(text);
        return LadderDiagram.Create(lines, lines);
    }

    [Fact]
    public void 回路の途中ではページを変えない()
    {
        // 高さ 1、2、1 の回路
        var d = Diagram("LD X0\nOUT Y0\nLD X1\nOR X2\nOUT Y1\nLD X3\nOUT Y2");
        Assert.Equal(4, d.Height);
        Assert.Equal([new(0, 0, 4)], LadderPages.Split(d, i => i == 0 ? 4 : 4));
        Assert.Equal([new(0, 0, 1), new(1, 1, 4)], LadderPages.Split(d, i => i == 0 ? 2 : 5));
        Assert.Equal([new(0, 0, 1), new(1, 1, 3), new(2, 3, 4)], LadderPages.Split(d, i => i == 0 ? 2 : 2));
    }

    [Fact]
    public void 最初のページに入らなければ次のページから始める() =>
        Assert.Equal([new(1, 0, 1)], LadderPages.Split(Diagram("LD X0\nOUT Y0"), i => i == 0 ? 0.4 : 5));

    [Fact]
    public void 一ページ目だけ低い2列でも順番に入れる()
    {
        var d = Diagram(string.Concat(Enumerable.Range(0, 9).Select(i => $"LD X{i}\nOUT Y{i}\n")));
        Assert.Equal([new(0, 0, 2), new(1, 2, 4), new(2, 4, 7), new(3, 7, 9)], LadderPages.Split(d, i => i < 2 ? 2 : 3));
    }

    [Fact]
    public void 一ページに入らない回路は行の境目で分ける()
    {
        var d = Diagram("LD X0\n" + string.Concat(Enumerable.Range(1, 9).Select(i => $"OR X{i}\n")) + "OUT Y0");
        Assert.Equal([new(0, 0, 4), new(1, 4, 8), new(2, 8, 10)], LadderPages.Split(d, i => i == 0 ? 4.7 : 4.7));
    }

    [Fact]
    public void 分けた範囲に抜けと重なりがない()
    {
        var d = Diagram(string.Concat(Enumerable.Range(0, 40).Select(i => $"LD X{i:X}\nOR M{i}\n{(i % 3 == 0 ? "OR M100\n" : "")}OUT Y{i:X}\n")));
        var parts = LadderPages.Split(d, i => i == 0 ? 3.3 : 11.8);
        Assert.Equal(0, parts[0].Top);
        Assert.Equal(d.Height, parts[^1].Bottom);
        Assert.All(parts.Zip(parts.Skip(1)), p => Assert.Equal(p.First.Bottom, p.Second.Top));
        Assert.All(parts, p => Assert.True(p.Bottom - p.Top <= (p.Slot == 0 ? 3.3 : 11.8)));
        Assert.Equal(parts.Count, parts.Select(p => p.Slot).Distinct().Count());
    }

    [Fact]
    public void 回路がなければ何も出さない() => Assert.Empty(LadderPages.Split(new LadderDiagram(), i => i == 0 ? 5 : 5));
}
