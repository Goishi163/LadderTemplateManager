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
    public string TemplateFolder => Path.Combine(Root, "Templates");
    public string OutputFolder => Path.Combine(Root, "Output");
    private string SettingsPath => Path.Combine(Root, "settings.json");

    public TemplateStore(string root)
    {
        Root = root;
        Directory.CreateDirectory(TemplateFolder);
        Directory.CreateDirectory(OutputFolder);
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

    public AppSettings LoadSettings()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void SaveSettings(AppSettings s) => WriteAtomic(SettingsPath, JsonSerializer.Serialize(s, Json));

    /// <summary>完成したラダーをCSVに書き出し、そのパスを返す。</summary>
    public string WriteOutput(string templateName, string csv, DateTime now)
    {
        var bad = Path.GetInvalidFileNameChars().Concat("\\/:*?\"<>|").ToHashSet();
        var name = new string(templateName.Select(c => bad.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        var path = Path.Combine(OutputFolder, $"{name}_{now:yyyyMMdd_HHmmss}.csv");
        GxWorks3Csv.Write(path, csv);
        return path;
    }

    private static void WriteAtomic(string path, string text)
    {
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
