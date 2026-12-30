using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>「○○指令」の ○○ を「動作」に変えるような、コメントの文字置換。</summary>
public static partial class CommentText
{
    // 見た目が同じで別の文字。どれを使って登録しても同じ文字とみなす
    private const string Circles = "[○◯〇]";

    [GeneratedRegex(Circles + "+|△+|▽+|□+|◇+|☆+|●+|▲+|▼+|■+|◆+|★+|×{2,}")]
    private static partial Regex PlaceholderRegex();

    /// <summary>コメントに使われている ○○ や △△ を、出てくる順に返す。</summary>
    public static List<string> FindPlaceholders(IEnumerable<string> comments) =>
        comments.SelectMany(c => PlaceholderRegex().Matches(c).Select(m => Regex.Replace(m.Value, Circles, "○"))).Distinct().ToList();

    /// <summary>まとめて置き換える。置き換えた後の文字は、もう一度置き換えない。置換後が空の組は何もしない。</summary>
    public static string Replace(string text, IEnumerable<(string From, string To)> pairs)
    {
        // 「○○○」と「○○」があるときは、長い方を先に当てはめる
        var list = pairs.Where(p => p.From.Length > 0 && p.To.Length > 0).OrderByDescending(p => p.From.Length).ToList();
        if (list.Count == 0 || text.Length == 0) return text;
        var pattern = string.Join('|', list.Select((p, i) => $"(?<p{i}>{Regex.Replace(Regex.Escape(p.From), Circles, Circles)})"));
        return Regex.Replace(text, pattern, m => list[Enumerable.Range(0, list.Count).First(i => m.Groups[$"p{i}"].Success)].To);
    }
}
