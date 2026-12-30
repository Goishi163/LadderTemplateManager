namespace LadderTemplates.Core;

/// <summary>画面でまとめて見せるための、デバイスの種類。Order の順に並べる。</summary>
public sealed record DeviceGroup(int Order, string Label)
{
    private static readonly DeviceGroup[] All = new (string Label, string Prefixes)[]
    {
        ("X 入力", "X DX"), ("Y 出力", "Y DY"), ("M 内部リレー", "M"), ("L ラッチリレー", "L"), ("B リンクリレー", "B"),
        ("F アナンシエータ", "F"), ("S ステップリレー", "S BL"), ("T タイマ", "T TS TC TN"), ("ST 積算タイマ", "ST STS STC STN"),
        ("LT ロングタイマ", "LT LTS LTC LTN LST LSTS LSTC LSTN"), ("C カウンタ", "C CS CC CN"), ("LC ロングカウンタ", "LC LCS LCC LCN"),
        ("D データレジスタ", "D"), ("W リンクレジスタ", "W"), ("R ファイルレジスタ", "R ZR RD"), ("Z インデックスレジスタ", "Z LZ"),
        ("SM・SB 特殊リレー", "SM SB"), ("SD・SW 特殊レジスタ", "SD SW"), ("P・I ポインタ", "P I"), ("N ネスティング", "N"),
    }.Select((g, i) => new DeviceGroup(i, g.Label) { Prefixes = g.Prefixes.Split(' ') }).ToArray();

    private string[] Prefixes { get; init; } = [];
    public static readonly DeviceGroup Unit = new(100, "ユニット・リンク直接"), Shared = new(101, "番号を共用"),
        Labels = new(99, "ラベル"), Constant = new(102, "定数"), Other = new(103, "その他");

    /// <summary>D100、D100.5、K50 などの種類。</summary>
    public static DeviceGroup Of(string value)
    {
        if (Device.IsConstant(value)) return Constant;
        if (!Device.TrySplit(value.TrimStart('#'), PlcSeries.IqR, out _, out var device, out _, out _)) return Core.Label.IsLabel(value) ? Labels : Other;
        return Device.TryParse(device, PlcSeries.IqR, out var prefix, out _, out _)
            ? All.FirstOrDefault(g => g.Prefixes.Contains(prefix)) ?? Other : Unit;
    }

    /// <summary>変数の種類。M(n) と D(n) のように複数の種類で使っていれば「番号を共用」にする。</summary>
    public static DeviceGroup Of(IEnumerable<LadderLine> lines, string name, string value)
    {
        var groups = TemplateEngine.PrefixesOf(lines, name).Select(p => p switch
        {
            "" => Of(value),
            "K" => Constant,
            _ => Of(p + "0"),
        }).Distinct().ToList();
        return groups.Count switch { 0 => Other, 1 => groups[0], _ => Shared };
    }

    /// <summary>種類の順、同じ種類の中では番号の順に並べるためのキー。番号のないものは元の順のまま後ろに置く。</summary>
    public static int NumberOf(string device, PlcSeries series) =>
        Device.TrySplit(device, series, out _, out var d, out _, out _) && Device.TryParse(d, series, out _, out _, out var n) ? n : int.MaxValue;

    public bool Equals(DeviceGroup? other) => other?.Order == Order;
    public override int GetHashCode() => Order;
}
