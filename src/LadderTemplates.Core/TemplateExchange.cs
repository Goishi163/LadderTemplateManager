using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LadderTemplates.Core;

/// <summary>読み込むテンプレートが、いまの一覧とどう重なるか。</summary>
/// <remarks>Variant は、いまあるテンプレートの「使うもの」だけを変えたもの。同じタイトルのまま、別のテンプレートとして追加できる。</remarks>
public enum ImportState { New, Same, Variant, Conflict }

public sealed record ImportItem(LadderTemplate Template, ImportState State, LadderTemplate? Current);

/// <summary>テンプレートを1つのファイルにまとめて、別のPCへ渡す。</summary>
public static partial class TemplateExchange
{
    public const string Extension = ".ltpl";
    private const string FormatName = "LadderTemplates";
    private const int Version = 1;

    private sealed class Package
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public PlcSeries Series { get; set; }
        public List<LadderTemplate?>? Templates { get; set; }
        /// <summary>一覧の順番。前の版が書いたファイルにはなく、前の版で読むと無視される。</summary>
        public TemplateOrder? Order { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static byte[] Export(IEnumerable<LadderTemplate> templates, PlcSeries series, TemplateOrder? order = null) => JsonSerializer.SerializeToUtf8Bytes(
        new Package { Format = FormatName, Version = Version, Series = series, Templates = [.. templates], Order = order }, Json);

    /// <summary>ファイルを読む。壊れていれば LadderFormatException にし、一部だけを読み込むことはしない。</summary>
    public static (List<LadderTemplate> Templates, PlcSeries Series) Read(byte[] file)
    {
        Package? p;
        try { p = JsonSerializer.Deserialize<Package>(file.AsSpan().StartsWith("\uFEFF"u8) ? file.AsSpan(3) : file, Json); }
        catch (JsonException) { p = null; }
        if (p?.Format != FormatName || p.Templates == null)
            throw new LadderFormatException("このアプリでエクスポートしたファイルではないか、ファイルが壊れています。");
        if (p.Version > Version) throw new LadderFormatException("新しい版のアプリで作られたファイルです。アプリを新しくしてから読み込んでください。");
        var ids = new HashSet<string>();
        foreach (var t in p.Templates)
        {
            if (t is not { Name: not null, Category: not null, Description: not null, Links: not null, Body: not null, Variables: not null, Comments: not null }
                || t.Name.Trim().Length == 0 || t.Links.Contains(null!) || t.Comments.Values.Any(c => c == null)
                || t.Variables.Any(v => v is not { Name: not null, Comment: not null, Default: not null })
                || t.Order == null || t.Order.Contains(null!) || t.Labels == null || t.Structs == null || t.Labels.Any(Broken) || t.Structs.Any(d => d is not { Name: not null, Members: not null } || d.Members.Any(Broken))
                || t.Clip?.Any(c => c is not { Name: not null, Data: not null }) == true)
                throw new LadderFormatException("ファイルの中のテンプレートが壊れています。");
            // Id は保存するファイル名になるので、決まった文字だけを受け付ける
            if (t.Id == null || !IdRegex().IsMatch(t.Id) || !ids.Add(t.Id)) ids.Add(t.Id = Guid.NewGuid().ToString("N"));
        }
        return ([.. p.Templates.OfType<LadderTemplate>()], p.Series);
    }

    /// <summary>ファイルに入っている一覧の順番。Read で読めたファイルに使う。</summary>
    public static TemplateOrder ReadOrder(byte[] file) =>
        JsonSerializer.Deserialize<Package>(file.AsSpan().StartsWith("\uFEFF"u8) ? file.AsSpan(3) : file, Json)?.Order?.Clean() ?? new();

    private static bool Broken(LabelDefinition? l) =>
        l is not { Name: not null, DataType: not null, Class: not null, Device: not null, Initial: not null, Constant: not null, Comment: not null };

    /// <summary>いまの一覧と比べる。Id か、分類と名前が同じなら、同じテンプレートとみなす。
    /// ただし、使うもの (ラベル、構造体、FB) が違えば、同じ名前でも別のテンプレートとする。</summary>
    public static List<ImportItem> Compare(IEnumerable<LadderTemplate> incoming, IReadOnlyCollection<LadderTemplate> current) =>
        incoming.Select(t =>
        {
            if (current.FirstOrDefault(c => Content(c) == Content(t)) is { } same) return new ImportItem(t, ImportState.Same, same);
            var alike = current.Where(c => c.Uses.SequenceEqual(t.Uses)).ToList();
            var old = alike.FirstOrDefault(c => c.Id == t.Id) ?? alike.FirstOrDefault(c => c.Name == t.Name && c.Category == t.Category);
            if (old != null) return new ImportItem(t, ImportState.Conflict, old);
            old = current.FirstOrDefault(c => c.Id == t.Id);
            return new ImportItem(t, old == null ? ImportState.New : ImportState.Variant, old);
        }).ToList();

    /// <summary>「自己保持 (2)」のように、まだ使っていない名前を作る。</summary>
    public static string UniqueName(string name, IEnumerable<string> used)
    {
        var names = used.ToHashSet();
        if (!names.Contains(name)) return name;
        var n = 2;
        while (names.Contains($"{name} ({n})")) n++;
        return $"{name} ({n})";
    }

    /// <summary>Id を除いた中身。書いた順番の違いは無視する。</summary>
    internal static string Content(LadderTemplate t) => JsonSerializer.Serialize(new
    {
        t.Name, t.Category, t.Description, t.Links, Body = t.Body.ReplaceLineEndings("\n").Trim(),
        Variables = t.Variables.OrderBy(v => v.Name, StringComparer.Ordinal),
        Comments = t.Comments.OrderBy(c => c.Key, StringComparer.Ordinal), t.Clip, t.Order, t.Labels, t.Structs, t.UsesLabels, t.UsesStructs, t.UsesFbs,
    }, Json);

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,64}\z")] private static partial Regex IdRegex();
}
