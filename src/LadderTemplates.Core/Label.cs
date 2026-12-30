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

    /// <summary>「.5」や「.F」はビット、それ以外は構造体のメンバ。</summary>
    public static bool IsBit(string member) => member.Length == 2 && member[0] == '.' && char.IsAsciiHexDigit(member[1]);
}
