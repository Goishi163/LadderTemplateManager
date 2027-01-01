using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LadderTemplates.Core;

/// <summary>テンプレートを1つ1ファイルのJSONで保存する。フォルダごとコピーすれば他のPCへ移せる。</summary>
public sealed class TemplateStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Root { get; }
    public string TemplateFolder { get; private set; }
    public string OutputFolder => Path.Combine(Root, "Output");
    private string SettingsPath => Path.Combine(Root, "settings.json");

    /// <param name="root">設定と、書き出したファイルを置くフォルダ</param>
    /// <param name="templateFolder">テンプレートの保存場所。後から UseFolder で変えられる</param>
    public TemplateStore(string root, string? templateFolder = null)
    {
        Root = root;
        TemplateFolder = templateFolder ?? Path.Combine(root, "Templates");
        Directory.CreateDirectory(TemplateFolder);
        Directory.CreateDirectory(OutputFolder);
    }

    public void UseFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        TemplateFolder = folder;
    }

    /// <summary>以前の版が入れた見本のうち、書き換えていないものを消す。</summary>
    public void RemoveSamples()
    {
        foreach (var t in LoadAll(out _).Where(SampleTemplates.IsUntouched))
        {
            try { Delete(t); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // 次の起動でもう一度消す
        }
    }

    public List<LadderTemplate> LoadAll(out List<string> failedFiles)
    {
        var list = new List<LadderTemplate>();
        failedFiles = [];
        foreach (var file in Directory.EnumerateFiles(TemplateFolder, "*.json"))
        {
            try
            {
                var t = JsonSerializer.Deserialize<LadderTemplate>(File.ReadAllText(file), Json);
                if (t is null) { failedFiles.Add(Path.GetFileName(file)); continue; }
                // ファイル名を正とする。コピーして増やしたファイルが元のものを上書きしないため
                t.Id = Path.GetFileNameWithoutExtension(file);
                list.Add(t);
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                failedFiles.Add(Path.GetFileName(file));
            }
        }
        return list.OrderBy(t => t.Category, StringComparer.CurrentCulture)
            .ThenBy(t => t.Name, StringComparer.CurrentCulture).ThenBy(t => t.FullName, StringComparer.Ordinal).ToList();
    }

    public void Save(LadderTemplate t) =>
        WriteAtomic(Path.Combine(TemplateFolder, t.Id + ".json"), JsonSerializer.Serialize(t, Json));

    public void Delete(LadderTemplate t) => File.Delete(Path.Combine(TemplateFolder, t.Id + ".json"));

    public const string BackupFolder = "控え";

    /// <summary>まとめて書き換える前に、いまのファイルをそのまま写しておく。</summary>
    /// <returns>写した先。写すものがなければ null</returns>
    public string? Backup(IEnumerable<LadderTemplate> templates, DateTime now)
    {
        var files = templates.Select(t => Path.Combine(TemplateFolder, t.Id + ".json")).Where(File.Exists).ToList();
        if (files.Count == 0) return null;
        var parent = Path.Combine(TemplateFolder, BackupFolder);
        var folder = Path.Combine(parent, $"{now:yyyyMMdd_HHmmss}");
        for (var i = 2; Directory.Exists(folder); i++) folder = Path.Combine(parent, $"{now:yyyyMMdd_HHmmss}_{i}");
        Directory.CreateDirectory(folder);
        foreach (var f in files) File.Copy(f, Path.Combine(folder, Path.GetFileName(f)));
        return folder;
    }

    /// <summary>一覧の順番を書くファイル。テンプレート (*.json) として読まれないよう、拡張子を変えてある。</summary>
    public const string OrderFile = "並び順.txt";

    public TemplateOrder LoadOrder()
    {
        try { return JsonSerializer.Deserialize<TemplateOrder>(File.ReadAllText(Path.Combine(TemplateFolder, OrderFile)), Json)?.Clean() ?? new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void SaveOrder(TemplateOrder order) => WriteAtomic(Path.Combine(TemplateFolder, OrderFile), JsonSerializer.Serialize(order, Json));

    public AppSettings LoadSettings() => LoadSettings(Root);

    /// <summary>保存場所を決める前に、設定だけを読む。</summary>
    public static AppSettings LoadSettings(string root)
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path.Combine(root, "settings.json")), Json) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void SaveSettings(AppSettings s) => WriteAtomic(SettingsPath, JsonSerializer.Serialize(s, Json));

    private static void WriteAtomic(string path, string text)
    {
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
