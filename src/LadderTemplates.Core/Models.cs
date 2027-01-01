namespace LadderTemplates.Core;

/// <summary>X/Y の番号の数え方が異なるため、シリーズを区別する。</summary>
public enum PlcSeries
{
    /// <summary>MELSEC iQ-F (FX5)。X/Y は8進数。</summary>
    IqF,
    /// <summary>MELSEC iQ-R。X/Y は16進数。</summary>
    IqR,
}

public sealed class TemplateVariable
{
    public string Name { get; set; } = "";
    public string Comment { get; set; } = "";
    /// <summary>入力欄に最初から入れておく値。空でもよい。</summary>
    public string Default { get; set; } = "";
}

public sealed class LadderTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>参考URL。開くときは ReferenceLink で確かめる。</summary>
    public List<string> Links { get; set; } = [];
    /// <summary>命令リスト。デバイスは {変数名} または {変数名+1} と書く。</summary>
    public string Body { get; set; } = "";
    public List<TemplateVariable> Variables { get; set; } = [];
    /// <summary>デバイスコメント。キーは本文での書き方で、M(n+1) のようになる。</summary>
    public Dictionary<string, string> Comments { get; set; } = [];
    /// <summary>ラベルの定義。名前は登録したときのままで、使うときに変えた名前は出力するときに反映する。</summary>
    public List<LabelDefinition> Labels { get; set; } = [];
    public List<StructDefinition> Structs { get; set; } = [];
    /// <summary>登録の画面で並べ替えた、デバイスの表の順番。行の書き方 (M(n+1) など) を並べる。並べ替えていなければ空。</summary>
    public List<string> Order { get; set; } = [];
    /// <summary>登録の画面のチェック。null は、チェックのなかった版で保存したもの。InferUses で中身から決める。</summary>
    public bool? UsesLabels { get; set; }
    public bool? UsesStructs { get; set; }
    public bool? UsesFbs { get; set; }
    /// <summary>GX Works3 からコピーした回路。あれば GX Works3 へ直接貼り付けられる。</summary>
    public List<ClipFormat>? Clip { get; set; }

    public LadderTemplate Copy(string id) => new()
    {
        Id = id, Name = Name, Category = Category, Description = Description, Links = [.. Links], Body = Body, Clip = Clip, Comments = new(Comments),
        Variables = Variables.Select(v => new TemplateVariable { Name = v.Name, Comment = v.Comment, Default = v.Default }).ToList(),
        Order = [.. Order], UsesLabels = UsesLabels, UsesStructs = UsesStructs, UsesFbs = UsesFbs,
        Labels = Labels.Select(l => l.Copy()).ToList(), Structs = Structs.Select(s => s.Copy()).ToList(),
    };

    /// <summary>チェックした種類の名前。同じタイトルの、FB を使う版と使わない版を見分けるのに使う。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<string> Uses => new[] { (UsesLabels, "ラベル"), (UsesStructs, "構造体"), (UsesFbs, "FB") }.Where(u => u.Item1 == true).Select(u => u.Item2).ToList();

    /// <summary>タイトルに、使うものを付けた名前。「シリンダ前進 (ラベル、FB)」</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string FullName => Uses.Count > 0 ? $"{Name} ({string.Join("、", Uses)})" : Name;

    /// <summary>まだ決まっていないチェックを、中身に合わせて付ける。
    /// 構造体は、その型のラベルがないと使えないので、構造体を使うものはラベルも使うものとする。以前の版では、構造体だけにも付けられた。</summary>
    public void InferUses()
    {
        var (labels, structs, fbs) = LabelTable.FindUses(Body, Variables);
        UsesLabels ??= labels || Labels.Count > 0;
        UsesStructs ??= structs || Structs.Count > 0;
        UsesFbs ??= fbs;
        if (UsesStructs == true) UsesLabels = true;
    }

    /// <summary>「搬送/コンベア」を、上の分類から順に分ける。</summary>
    public static string[] CategoryPath(string category) =>
        category.Split((char[])['/', '／'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class AppSettings
{
    public PlcSeries Series { get; set; } = PlcSeries.IqR;
    /// <summary>左の一覧で閉じてある分類。</summary>
    public List<string> Collapsed { get; set; } = [];
    /// <summary>テンプレートの保存場所。空なら、EXE と同じフォルダの「テンプレート」。</summary>
    public string TemplateFolder { get; set; } = "";
    /// <summary>前回使った保存場所。EXE を別のフォルダに置き直したときに、そこから引き継ぐ。</summary>
    public string LastFolder { get; set; } = "";
    /// <summary>左のテンプレートの一覧を隠している。</summary>
    public bool HidesList { get; set; }
    /// <summary>ラダーの左の、番号を入れる表を隠している。</summary>
    public bool HidesTable { get; set; }
    /// <summary>右のラダーを隠して、表を大きく出す。表と両方は隠さない。</summary>
    public bool HidesLadder { get; set; }
    /// <summary>ラベルのテンプレートを「ラベルのまま」で出力する。選んでいなければ、実デバイスで始める。</summary>
    public bool KeepsLabels { get; set; }
    /// <summary>印刷の画面で最後に選んだもの。</summary>
    public PrintSettings Print { get; set; } = new();
}

public sealed class LadderFormatException(string message) : Exception(message);

public class PrintSettings
{
    /// <summary>「A4」か「A3」。</summary>
    public string Paper { get; set; } = "A4";
    public bool Landscape { get; set; }
    public string Printer { get; set; } = "";
}
