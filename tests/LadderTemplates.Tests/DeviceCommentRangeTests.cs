using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public class DeviceCommentRangeTests
{
    [Fact]
    public void Comments_are_split_into_consecutive_ranges()
    {
        (string, string)[] items = [("X51", "停止"), ("M200", "a"), ("X50", "起動"), ("X5F", "前"), ("X60", "後"), ("M202", "c"), ("M201", ""), ("D0.5", "bit"), ("X050", "重複")];
        var ranges = DeviceCommentRange.Create(items, PlcSeries.IqR);
        Assert.Equal(["X50～X51", "X5F～X60", "M200", "M202", "D0.5"], ranges.Select(r => r.Title));
        // GX Works3 でコメントの列をコピーしたときと同じ、1列だけの文字
        Assert.Equal("起動\r\n停止\r\n", ranges[0].Text);
        // iQ-F の X は8進数なので、X7 の次は X10
        Assert.Equal(["X7～X10"], DeviceCommentRange.Create([("X7", "a"), ("X10", "b")], PlcSeries.IqF).Select(r => r.Title));
    }
}
