using System.Text;
using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>命令リスト1行。Mnemonic が空なら行間ステートメント (内容は Note)。</summary>
public sealed record LadderLine(int LineNumber, string Mnemonic, IReadOnlyList<string> Args, string Note)
{
    public bool IsStatement => Mnemonic.Length == 0;
    /// <summary>FB か FUN の回路ブロックの始まりと終わりの印。GX Works3 の書き方に合わせてある。</summary>
    public bool IsBlockStart => IsStatement && Note is "*;FB BLK START" or "*;FUN BLK START";
    public bool IsBlockEnd => IsStatement && Note is "*;FB BLK END" or "*;FUN BLK END";
    /// <summary>「FBCALL FBの名前 インスタンス名」。FB の名前は変数にしない。</summary>
    public bool IsFbCall => Mnemonic is "FBCALL" or "FUNCALL";
    /// <summary>FBCALL に続く「IN1 IN:BOOL」のような、入出力ラベルの説明。</summary>
    public bool IsFbParam => Args.Count == 1 && Regex.IsMatch(Args[0], "^(IN|OUT|IN_OUT):");
    /// <summary>デバイスやラベルを書ける引数。</summary>
    public IEnumerable<string> Operands => IsPointer ? [Mnemonic] : IsFbParam ? [] : IsFbCall ? Args.Skip(1) : Args;

    /// <summary>引数をビット1点として使う命令。</summary>
    public bool IsBitUse => Args.Count == 1 && (Mnemonic is "OUT" or "SET" or "RST" or "PLS" or "PLF" || LadderDiagram.IsBitContact(Mnemonic));

    public bool IsPointer => Args.Count == 0 && Regex.IsMatch(Mnemonic, @"^[PI](\d+|\([^()]+\))$");

    public override string ToString()
    {
        if (IsStatement) return ";" + Note;
        var s = string.Join(' ', Args.Prepend(Mnemonic));
        return Note.Length > 0 ? $"{s} ;{Note}" : s;
    }
}

public static class InstructionList
{
    /// <summary>テキストを行ごとに分解する。END は出力時に付けるので取り除く。</summary>
    public static List<LadderLine> Parse(string body)
    {
        var result = new List<LadderLine>();
        var number = 0;
        foreach (var raw in body.ReplaceLineEndings("\n").Split('\n'))
        {
            number++;
            var line = raw.Replace('\t', ' ').Replace('\u3000', ' ').Trim();
            if (line.Length == 0) continue;
            var (code, note) = SplitNote(line);
            var tokens = Tokenize(code);
            if (tokens.Count == 0) { result.Add(new(number, "", [], note)); continue; }
            var parsed = Create(number, tokens, note);
            if (parsed.Mnemonic != "END") result.Add(parsed);
        }
        return result;
    }

    internal static LadderLine Create(int number, List<string> tokens, string note)
    {
        var line = new LadderLine(number, tokens[0], tokens.Skip(1).ToList(), note);
        if (line.IsFbParam || tokens[0].Contains('{') || tokens[0].Contains('(')) return line;
        line = line with { Mnemonic = tokens[0].ToUpperInvariant() };
        if (line.Mnemonic != "FBCALL") return line;
        // 「FBCALL FB1 (Inst)」「FBCALL FB1(Inst)」のかっこを外す。M(n) のかっこは残す
        var m = Regex.Match(string.Join(' ', line.Args), @"^(?<type>[^\s(]+)\s*\((?<name>[^()]+|[A-Z]+\([^()]+\))\)$");
        return m.Success ? line with { Args = [m.Groups["type"].Value, m.Groups["name"].Value] } : line;
    }

    public static (string Code, string Note) SplitNote(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ';' && !quoted) return (line[..i].Trim(), line[(i + 1)..].Trim());
        }
        return (line, "");
    }

    /// <summary>空白で区切る。"..." の中の空白は残し、M(n + 1) や {a + 1} の中の空白は詰める。</summary>
    public static List<string> Tokenize(string code)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        var depth = 0;
        foreach (var c in code)
        {
            if (c == '"') quoted = !quoted;
            if (!quoted && (c is '(' or '{')) depth++;
            if (!quoted && (c is ')' or '}') && depth > 0) depth--;
            if (char.IsWhiteSpace(c) && !quoted && depth > 0) continue;
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
            }
            else sb.Append(c);
        }
        if (sb.Length > 0) tokens.Add(sb.ToString());
        return tokens;
    }

    public static string ToText(IEnumerable<LadderLine> lines) => string.Join(Environment.NewLine, lines);
}
