using System.Text;
using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>
/// 配列の要素ごとのコメント。GX Works3 では「ラベルコメント」ウィンドウで付ける (オペレーティングマニュアル SH-081214「ラベルコメントの設定」)。
/// 付けられるのは、配列のラベル (Data[0])、構造体の配列 (Cyl[0])、構造体の定義の中の配列のメンバ (Pos[0])。
/// Cyl[0].Open のように、要素の中のメンバへ個別に付けることはできない。
/// 独自の形式は、1.130 で実際にコピーしたデータに合わせた。
/// </summary>
public static partial class LabelElements
{
    /// <summary>「ラベルコメント」ウィンドウの形式。行の数、列の数、文字の順。</summary>
    public const string CommentFormat = "GXW3::InstructionSelectionWnd::LabelCommentData";
    /// <summary>ラベルの画面で行をコピーしたときに付く、行ごとの要素のコメント。</summary>
    public const string RowFormat = "SWnDN-GPPW3 HeaderWnd::ItemElementData";
    /// <summary>「ラベルコメント」ウィンドウで扱える要素の数。</summary>
    public const int Max = 1024;

    [GeneratedRegex(@"\((-?\d{1,9})\.\.(-?\d{1,9})\)\s*$")] private static partial Regex RangeRegex();
    [GeneratedRegex(@"^(?<name>[^\[\]]+)\[(?<index>-?\d{1,9})\]$")] private static partial Regex ElementRegex();

    /// <summary>「ビット(0..7)」なら 0 と 8。配列でないもの、範囲をラベルで書いたもの、2次元以上のものは null。</summary>
    public static (int First, int Count)? RangeOf(string dataType)
    {
        if (RangeRegex().Match(dataType) is not { Success: true } m) return null;
        int first = int.Parse(m.Groups[1].Value), last = int.Parse(m.Groups[2].Value);
        return last < first ? null : (first, Math.Min(Max, last - first + 1));
    }

    /// <summary>「Data[3]」を、名前と番号に分ける。Data[i] のように番号でないものは分けない。</summary>
    public static bool TrySplit(string label, out string name, out int index)
    {
        (name, index) = ("", 0);
        if (ElementRegex().Match(label.Trim()) is not { Success: true } m) return false;
        (name, index) = (m.Groups["name"].Value, int.Parse(m.Groups["index"].Value));
        return true;
    }

    /// <summary>「ラベルコメント」ウィンドウでコピーした表 (Data[0]、コメント) か。違えば null。</summary>
    public static List<(string Name, int Index, string Comment)>? ParseText(string text)
    {
        var rows = CommentTable.Parse(text).Where(r => r.Any(c => c.Trim().Length > 0)).ToList();
        if (rows.Count == 0 || rows.Any(r => r.Count > 2)) return null;
        var found = new List<(string, int, string)>();
        foreach (var r in rows)
            if (TrySplit(r[0], out var name, out var index)) found.Add((name, index, r.Count > 1 ? CommentTable.Clean(r[1]) : ""));
        return found.Count > 0 ? found : null;
    }

    /// <summary>先頭の要素から、コメントのある最後の要素まで。1つもなければ空。</summary>
    public static List<string> Comments(LabelDefinition label)
    {
        if (label.Elements == null || RangeOf(label.DataType) is not { } range) return [];
        var all = Enumerable.Range(range.First, range.Count).Select(label.GetElement).ToList();
        return all[..(all.FindLastIndex(c => c.Length > 0) + 1)];
    }

    /// <summary>「ラベルコメント」ウィンドウのコメントの列に貼り付ける形。</summary>
    public static byte[] ToClip(IReadOnlyList<string> comments)
    {
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        w.Write(comments.Count);
        w.Write(1);
        foreach (var c in comments)
        {
            // MFC の CString の書き方
            w.Write([0xFF, 0xFE, 0xFF]);
            if (c.Length < 255) w.Write((byte)c.Length);
            else { w.Write((byte)255); w.Write((ushort)Math.Min(c.Length, 0xFFFD)); }
            w.Write(Encoding.Unicode.GetBytes(c.Length > 0xFFFD ? c[..0xFFFD] : c));
        }
        return m.ToArray();
    }

    /// <summary>
    /// ラベルの画面でコピーしたデータ (RowFormat) から、行ごとの要素のコメントを読む。
    /// 行ごとに 1バイトと要素の数があり、要素ごとに 整数2つ、番号、整数、コメントが並ぶ。知らない並びなら null。
    /// </summary>
    public static List<Dictionary<int, string>>? ParseRows(byte[] data)
    {
        try
        {
            var r = new BinaryReader(new MemoryStream(data));
            var rows = new List<Dictionary<int, string>>();
            var count = r.ReadInt32();
            if (count is < 0 or > 100_000) return null;
            for (var i = 0; i < count; i++)
            {
                if (r.ReadByte() != 0) return null;
                var row = new Dictionary<int, string>();
                for (var n = r.ReadInt32(); n > 0; n--)
                {
                    r.ReadInt32(); r.ReadInt32();
                    if (ReadString(r) is not { } index) return null;
                    r.ReadInt32();
                    if (ReadString(r) is not { } comment) return null;
                    // 2次元の番号やビットの指定は扱わない
                    if (int.TryParse(index, out var at) && CommentTable.Clean(comment) is { Length: > 0 } c) row[at] = c;
                }
                rows.Add(row);
            }
            return rows;
        }
        catch (EndOfStreamException) { return null; }
    }

    private static string? ReadString(BinaryReader r)
    {
        if (r.ReadByte() != 0xFF || r.ReadUInt16() != 0xFFFE) return null;
        int length = r.ReadByte();
        if (length == 255) length = r.ReadUInt16();
        var bytes = r.ReadBytes(length * 2);
        return bytes.Length == length * 2 ? Encoding.Unicode.GetString(bytes) : throw new EndOfStreamException();
    }
}
