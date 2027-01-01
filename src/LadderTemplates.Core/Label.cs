using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>
/// ラベル名。「Cyl[1].Open」を、変数にする部分「Cyl[1]」と、構造体のメンバやビットの「.Open」に分ける。
/// 使えない文字は GX Works3 オペレーティングマニュアル (SH-081214) 付録「ラベル名」による。
/// </summary>
public static partial class Label
{
    private const string Chars = @"[^\s!""#$%&'()*+,\-./:;<=>?@\[\\\]^`{|}~\u3000]";
    private const string NamePart = @"(?![0-9])" + Chars + "+";
    private const string IndexPart = @"(?:\[[^\[\]""{}();]+\])?";

    [GeneratedRegex("^(?<root>(?<name>" + NamePart + ")" + IndexPart + @")(?<member>(?:\.(?:" + NamePart + "|[0-9])" + IndexPart + ")*)$")]
    private static partial Regex LabelRegex();

    public static bool TryParse(string text, out string root, out string member)
    {
        root = member = "";
        var m = LabelRegex().Match(text);
        // デバイスと同じ名前はラベルにできない。D0.F はデバイスのビット、D0.Open は誤り
        if (!m.Success || Device.IsConstant(text) || IsDevice(text) || IsDevice(m.Groups["name"].Value)) return false;
        root = m.Groups["root"].Value;
        member = m.Groups["member"].Value;
        return true;
    }

    private static bool IsDevice(string s) => Device.TrySplit(s, PlcSeries.IqR, out _, out _, out _, out _);
    public static bool IsLabel(string text) => TryParse(text, out _, out _);

    /// <summary>配列の番号を除いた名前。「Cyl[1]」なら「Cyl」。ラベルの定義を探すときに使う。</summary>
    public static string BaseName(string root) => root.IndexOf('[') is > 0 and var i ? root[..i] : root;

    // 前に付く桁の指定。後ろは、ラベル名か {n} でなければならない (K4M0 はデバイス、K40 は定数)
    [GeneratedRegex(@"^(?<k>K[1-8])(?<rest>(?:\{|" + NamePart + ").*)$", RegexOptions.IgnoreCase)]
    private static partial Regex DigitRegex();
    [GeneratedRegex(@"^(?<head>.*\.)(?<k>K[1-8])(?<rest>" + NamePart + IndexPart + ")$", RegexOptions.IgnoreCase)]
    private static partial Regex MemberDigitRegex();

    /// <summary>
    /// ビットを4点ずつまとめる桁の指定を外す。「Cyl.K4Open」は Open から16点という意味で、メンバの名前は「Open」。
    /// 「K4Flag」「{n}.K4Open」「K4{n}」も同じ。指定がなければ digit は空で、元の文字を返す。
    /// </summary>
    public static string RemoveDigit(string arg, out string digit)
    {
        digit = "";
        if (arg.StartsWith('"')) return arg;
        var m = DigitRegex().Match(arg);
        if (m.Success && (m.Groups["rest"].Value[0] == '{' || IsLabel(arg) && IsLabel(m.Groups["rest"].Value)))
        {
            digit = m.Groups["k"].Value.ToUpperInvariant();
            return m.Groups["rest"].Value;
        }
        m = MemberDigitRegex().Match(arg);
        if (!m.Success || m.Groups["head"].Value is var head && head[0] != '{' && !IsLabel(head[..^1])) return arg;
        digit = m.Groups["k"].Value.ToUpperInvariant();
        return head + m.Groups["rest"].Value;
    }

    /// <summary>命令の引数から桁の指定を外す。接点やコイルは1点しか使えないので、K で始まる名前のラベルとみなして外さない。</summary>
    public static string RemoveDigit(string arg, LadderLine line, out string digit)
    {
        digit = "";
        return line.IsBitUse ? arg : RemoveDigit(arg, out digit);
    }

    /// <summary>「.5」や「.F」はビット、それ以外は構造体のメンバ。</summary>
    public static bool IsBit(string member) => member.Length == 2 && member[0] == '.' && char.IsAsciiHexDigit(member[1]);
}
