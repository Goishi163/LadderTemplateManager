using System.Text;

namespace LadderTemplates.Core;

/// <summary>
/// 回路と一緒に渡すデバイスコメント (DeviceCommentList、型は Dictionary&lt;string, List&lt;string&gt;&gt;)。
/// GX Works3 は、オプション「回路コピー時にデバイスコメントもコピーする」が「はい」のときだけここに書く。既定では空になっている。
/// 貼り付ける側は、オプションに関係なく、ここにあるコメントを登録する (1.130 で確認)。
/// 並びは、1.130 で実際にコピーしたデータに合わせた。
/// </summary>
internal static class ClipDeviceComments
{
    /// <summary>1つのデバイスに付けられるコメントの数。[表示][複数コメント][表示設定] の No.1～No.16。</summary>
    private const int Count = 16;
    /// <summary>日本語のコメントの場所 (No.6)。複数コメントを使っていないプロジェクトで、ここに入ることを確認した。</summary>
    private const int Japanese = 5;

    private const string Asm = ", mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
    private const string Str = "[System.String" + Asm + "]";
    private const string ListName = "System.Collections.Generic.List`1[" + Str + "]";
    private const string Pair = "[" + Str + ",[" + ListName + Asm + "]]";
    private const string DictionaryName = "System.Collections.Generic.Dictionary`2" + Pair;
    private const string PairName = "System.Collections.Generic.KeyValuePair`2" + Pair;
    private const string ComparerName = "System.Collections.Generic.GenericEqualityComparer`1[" + Str + "]";

    /// <summary>コメントの書き方を確かめた種類か。貼り付け全体が失敗しないように、ビットの指定やタイマの接点などは渡さない。</summary>
    public static string? NameOf(string device, PlcSeries series)
    {
        if (!Device.TryParse(device, series, out var prefix, out _, out var number)
            || prefix is "TS" or "TC" or "TN" or "CS" or "CC" or "CN" or "N" || prefix.Length == 3) return null;
        // X010 と X10 を同じ名前にそろえる。英字で始まる番号は、Device.Add と同じく 0 を付ける
        return Device.Add(prefix + "0", number, series);
    }

    /// <summary>コピー元のコメントを差し替える。ほかの言語のコメントは残す。</summary>
    public static string[] Replace(IReadOnlyList<string>? original, string comment)
    {
        var texts = Enumerable.Range(0, Math.Max(Count, original?.Count ?? 0)).Select(i => original?.ElementAtOrDefault(i) ?? "").ToArray();
        var at = texts[Japanese].Length > 0 ? Japanese : Array.FindIndex(texts, t => t.Length > 0);
        texts[at < 0 ? Japanese : at] = comment;
        return texts;
    }

    /// <summary>コメントの一覧を、新しいオブジェクトとして書く。</summary>
    /// <returns>一覧の番号</returns>
    public static int Write(BinaryWriter w, IReadOnlyList<(string Device, string[] Texts)> items, ref int nextId)
    {
        int dictionary = nextId++, comparer = nextId++, pairs = nextId++;
        Class(w, dictionary, DictionaryName, "Version", "Comparer", "HashSize", "KeyValuePairs");
        w.Write([0, 3, 0, 3]); // 値、クラス、値、クラス
        w.Write((byte)8); w.Write(ComparerName); w.Write((byte)8); w.Write(PairName + "[]");
        w.Write(items.Count); Reference(w, comparer); w.Write(Prime(items.Count)); Reference(w, pairs);

        Class(w, comparer, ComparerName);

        w.Write((byte)7); w.Write(pairs); w.Write((byte)0); w.Write(1); w.Write(items.Count); w.Write((byte)3); w.Write(PairName);
        int pairClass = 0, listClass = 0;
        var lists = new List<int>();
        foreach (var (device, _) in items)
        {
            var id = -nextId++; // 値型には負の番号が付く
            if (pairClass != 0) { w.Write((byte)1); w.Write(id); w.Write(pairClass); }
            else
            {
                Class(w, pairClass = id, PairName, "key", "value");
                w.Write([1, 3]); w.Write(ListName); // 文字、クラス
            }
            w.Write(NrbfDocument.TextRecord(nextId++, device));
            lists.Add(nextId);
            Reference(w, nextId++);
        }
        for (var i = 0; i < items.Count; i++)
        {
            var texts = items[i].Texts;
            var array = nextId++;
            if (listClass != 0) { w.Write((byte)1); w.Write(lists[i]); w.Write(listClass); }
            else
            {
                Class(w, listClass = lists[i], ListName, "_items", "_size", "_version");
                w.Write([6, 0, 0, 8, 8]); // 文字の配列、Int32、Int32
            }
            Reference(w, array); w.Write(texts.Length); w.Write(texts.Length);
            w.Write((byte)17); w.Write(array); w.Write(texts.Length);
            foreach (var text in texts) w.Write(NrbfDocument.TextRecord(nextId++, text));
        }
        return dictionary;
    }

    /// <summary>Dictionary の入れ物の数。.NET Framework と同じく素数にする。</summary>
    private static int Prime(int n)
    {
        for (n = Math.Max(n, 3); ; n++)
            if (Enumerable.Range(2, (int)Math.Sqrt(n) - 1).All(d => n % d != 0)) return n;
    }

    private static void Class(BinaryWriter w, int id, string name, params string[] members)
    {
        w.Write((byte)4); w.Write(id); w.Write(name); w.Write(members.Length);
        foreach (var m in members) w.Write(m);
    }

    private static void Reference(BinaryWriter w, int id) { w.Write((byte)9); w.Write(id); }
}
