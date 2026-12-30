using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

public enum ValueKind { Device, Constant, Other }

/// <summary>"X10" や "D100" のような単純なデバイス名の解釈。</summary>
public static partial class Device
{
    // 長い名前を先に並べる (SB を S より先に判定するため)
    internal const string Prefixes =
        "LSTS|LSTC|LSTN|LST|LTS|LTC|LTN|LCS|LCC|LCN|STS|STC|STN|TS|TC|TN|CS|CC|CN|"
        + "DX|DY|FD|FX|FY|LC|LT|LZ|RD|SB|SD|SM|ST|SW|ZR|BL|B|C|D|F|L|M|N|R|S|T|V|W|X|Y|Z|P|I";

    // 番号を計算できないが、全体を1つのデバイスとして扱うもの:
    // ユニット (U3E0\G100)、リンク直接 (J1\B0)、ブロック内のステップ (BL1\S5)、ローカルデバイス (#M0)、ユニット番号だけの指定 (U0、J1)
    private const string WholePattern =
        @"U[0-9][0-9A-F]*\\H?G\d+|J\d+\\(?:SB|SW|B|W|X|Y)[0-9A-F]+|BL\d+\\S\d+|#(?:" + Prefixes + @")[0-9A-F]+|U[0-9][0-9A-F]*|J\d+";

    [GeneratedRegex("^(?:" + WholePattern + ")$", RegexOptions.IgnoreCase)]
    private static partial Regex WholeRegex();

    [GeneratedRegex($"^({Prefixes})([0-9A-F]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DeviceRegex();

    [GeneratedRegex(@"^(K[+-]?\d+|H[0-9A-F]+|E[+-]?\d+(\.\d+)?([+-]\d+)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex ConstantRegex();

    /// <summary>桁指定 (K4M0)、ビット指定 (D0.F)、インデックス修飾 (D0Z1)、間接指定 (@D0) の本体部分。</summary>
    [GeneratedRegex($@"^(?<pre>@?(?:K\d)?)(?<dev>{WholePattern}|(?:{Prefixes})[0-9A-F]+)(?<post>(?:\.[0-9A-F])?)(?<idx>(?:L?Z\d+)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex QualifiedRegex();

    public static int Radix(string prefix, PlcSeries series) => prefix.ToUpperInvariant() switch
    {
        "X" or "Y" or "DX" or "DY" => series == PlcSeries.IqF ? 8 : 16,
        "B" or "W" or "SB" or "SW" => 16,
        _ => 10,
    };

    public static bool TryParse(string text, PlcSeries series, out string prefix, out string digits, out int number)
    {
        prefix = digits = "";
        number = 0;
        var m = DeviceRegex().Match(text);
        if (!m.Success) return false;
        prefix = m.Groups[1].Value.ToUpperInvariant();
        digits = m.Groups[2].Value.ToUpperInvariant();
        var radix = Radix(prefix, series);
        long n = 0;
        foreach (var c in digits)
        {
            var d = Convert.ToInt32(c.ToString(), 16);
            if (d >= radix) return false;
            n = n * radix + d;
            if (n > int.MaxValue) return false;
        }
        number = (int)n;
        return true;
    }

    public static bool IsConstant(string text) => ConstantRegex().IsMatch(text);

    /// <summary>入力値を検査する。問題がなければ null、あれば日本語の説明を返す。</summary>
    public static string? FindError(string value, PlcSeries series, out ValueKind kind)
    {
        kind = ValueKind.Other;
        if (value.Length == 0) return "入力してください";
        if (Label.IsLabel(value)) return null; // 配列の Data[0,1] には , を使える
        if (value.Any(c => char.IsWhiteSpace(c) || c is ';' or '{' or '}' or ','))
            return "空白や ; { } , は使えません";
        if (TryParse(value, series, out _, out _, out _)) { kind = ValueKind.Device; return null; }
        if (IsConstant(value)) { kind = ValueKind.Constant; return null; }
        if (TrySplit(value, series, out _, out _, out _, out _)) { kind = ValueKind.Device; return null; }

        var m = DeviceRegex().Match(value);
        if (m.Success)
        {
            var radix = Radix(m.Groups[1].Value, series);
            // M10A のように10進デバイスに英字が付くものはラベル名の可能性が残る
            if (radix == 8 && m.Groups[2].Value.All(char.IsAsciiDigit))
                return $"FX5の{m.Groups[1].Value.ToUpperInvariant()}は8進数です(8と9は使えません)";
        }
        return null;
    }

    /// <summary>デバイス番号に offset を足す。8進・16進と桁数の書き方を保つ。</summary>
    public static string Add(string value, int offset, PlcSeries series)
    {
        if (offset == 0) return value;
        if (value.Length > 1 && value[0] is 'K' or 'k' && long.TryParse(value[1..], out var k))
            return $"K{k + offset}";
        var m = QualifiedRegex().Match(value);
        if (!m.Success || !TryParse(m.Groups["dev"].Value, series, out var prefix, out var digits, out var number))
            throw new LadderFormatException($"「{value}」は番号を計算できないため {offset:+0;-0} できません");
        var result = number + offset;
        if (result < 0) throw new LadderFormatException($"「{value}」に {offset:+0;-0} すると0より小さくなります");
        var radix = Radix(prefix, series);
        var text = radix == 10 ? result.ToString() : Convert.ToString(result, radix).ToUpperInvariant();
        if (digits.Length > 1 && digits[0] == '0') text = text.PadLeft(digits.Length, '0');
        if (!char.IsAsciiDigit(text[0])) text = "0" + text;
        return m.Groups["pre"].Value.ToUpperInvariant() + prefix + text + (m.Groups["post"].Value + m.Groups["idx"].Value).ToUpperInvariant();
    }

    /// <summary>
    /// 引数を、前に付く文字 (K4 や @)、デバイス、ビット番号 (.F)、インデックス (Z1) に分ける。変数化に使う。
    /// </summary>
    public static bool TrySplit(string arg, PlcSeries series, out string pre, out string device, out string post, out string index)
    {
        pre = device = post = index = "";
        var m = QualifiedRegex().Match(arg);
        if (!m.Success) return false;
        var dev = m.Groups["dev"].Value;
        if (!WholeRegex().IsMatch(dev) && !TryParse(dev, series, out _, out _, out _)) return false;
        pre = m.Groups["pre"].Value;
        device = dev.ToUpperInvariant();
        post = m.Groups["post"].Value;
        index = m.Groups["idx"].Value.ToUpperInvariant();
        return true;
    }
}
