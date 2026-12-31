using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>「変数、デバイス、コメント」の表の1行。使う画面と登録の画面で共通。</summary>
public class DeviceRow(DeviceEntry entry, string comment, Func<string, string> replace, Action changed, bool isTemplate = false)
    : ObservableObject, ISheetRow
{
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#B3261E")),
        Orange = new SolidColorBrush(Color.Parse("#8A5A00")), Gray = new SolidColorBrush(Color.Parse("#555"));

    public DeviceEntry Entry { get; } = entry;
    public string Group => DeviceGroup.Label;
    /// <summary>並べ替えのときに決める種類。入力の途中で行が動かないよう、入力が終わってから変える。</summary>
    public DeviceGroup DeviceGroup { get; private set; } = DeviceGroup.Other;
    public string[] Keys => [Entry.Label, Device];

    /// <summary>登録の画面で書き換えた変数名。まだ本文に反映していないもの。</summary>
    public string? NewName { get; private set; }
    public string Label
    {
        get => Entry.Label;
        set
        {
            // 「X(a)」でも「a」だけでもよい
            var name = (value ?? "").Trim();
            if (name.EndsWith(')') && name.IndexOf('(') is >= 0 and var open) name = name[(open + 1)..^1].Trim();
            if (name.Length > 0 && name != Entry.Variable.Name) NewName = name;
        }
    }

    public string Device
    {
        get => Entry.Device;
        set
        {
            if (value == Entry.Device || Entry.IsFixed) return;
            // 空にしたら、自動の番号 (先頭の行は未入力) に戻す
            Entry.Typed = string.IsNullOrWhiteSpace(value) && !Entry.IsMaster ? null : value ?? "";
            changed();
        }
    }

    /// <summary>置き換える前のコメント。「○○」のまま持っておき、置換後の文字を何度でも変えられるようにする。</summary>
    public string Source { get; private set; } = comment;
    public string Comment
    {
        get => replace(Source);
        set
        {
            if (value == Comment) return;
            Source = value ?? "";
            changed();
        }
    }

    /// <summary>登録の画面では、番号を決めずに「使うときに入力」のままにできる。</summary>
    public bool IsBlank => isTemplate && Entry.IsMaster && Entry.Device.Length == 0;

    public string Status =>
        IsBlank ? "使うときに入力"
        : Entry.Error.Length > 0 ? Entry.Error
        : Entry.Warning.Length > 0 ? Entry.Warning
        : Entry.IsManual ? "個別に変更中(空で自動)"
        : Entry.FbType.Length > 0 ? $"FB {Entry.FbType} のインスタンス名"
        : Entry.IsFixed ? "番号は固定"
        : Entry.BitOf != null ? "" : !Entry.IsMaster ? "自動"
        : !Entry.IsUsed ? "先頭番号(回路では使っていません)" : "";
    public IBrush StatusBrush => IsBlank ? Gray : Entry.Error.Length > 0 ? Red : Entry.Warning.Length > 0 || Entry.IsManual ? Orange : Gray;

    public bool HasComment => Entry.IsUsed && TemplateEngine.IsCommentable(Entry.Device);
    public bool CanEdit(string column) => column switch
    {
        nameof(Comment) => HasComment,
        nameof(Device) => Entry.BitOf == null && !Entry.IsFixed,
        _ => isTemplate && Entry.IsMaster,
    };
    public string Get(string column) => column switch { nameof(Device) => Device, nameof(Comment) => Comment, _ => Label };
    public void Set(string column, string text)
    {
        if (column == nameof(Device)) Device = text;
        else if (column == nameof(Comment)) Comment = text;
        else Label = text;
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Device));
        OnPropertyChanged(nameof(Comment));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusBrush));
    }

    /// <summary>種類ごとに並べる。同じ種類の中は、登録で決めた順。決めていなければ、回路に出てくる順。</summary>
    public static List<DeviceRow> Sorted(IEnumerable<DeviceRow> rows, Func<DeviceRow, int> rank)
    {
        var list = rows.ToList();
        foreach (var r in list)
            if (r.IsBlank) r.DeviceGroup = DeviceGroup.Of(r.Entry.Prefix + "0");
            else if (r.Entry.Error.Length == 0 && r.Device.Length > 0) r.DeviceGroup = DeviceGroup.Of(r.Device);
            else if (r.DeviceGroup == DeviceGroup.Other) r.DeviceGroup = DeviceGroup.Of(r.Entry.Prefix + "0");
        return list.OrderBy(r => r.DeviceGroup.Order).ThenBy(rank).ToList();
    }

    /// <summary>種類の変わった行があれば並べ直す。なければ触らない (選んだ行を保つため)。</summary>
    public static void Regroup(ObservableCollection<DeviceRow> rows, DeviceTable table, Func<DeviceRow, int> rank)
    {
        var before = rows.Select(r => (r, r.Group)).ToList();
        var sorted = Sorted(table.Rows.Select(e => rows.First(r => r.Entry == e)), rank);
        if (sorted.Select(r => (r, r.Group)).SequenceEqual(before)) return;
        rows.Clear();
        foreach (var r in sorted) rows.Add(r);
    }

    /// <summary>回路図でデバイスの下に出すコメント。</summary>
    public static string Describe(LadderLine line, IReadOnlyList<DeviceRow> rows) =>
        string.Join(" / ", TemplateEngine.CommentKeys([line])
            .Select(k => rows.FirstOrDefault(r => r.Entry.Key == k && r.HasComment)?.Comment ?? "").Where(c => c.Length > 0));
}

/// <summary>「変数の値」の表の1行。値を変えると、その変数を使うデバイスがすべて変わる。</summary>
public class ValueRow(DeviceEntry entry, Func<PlcSeries> series, Action changed) : ObservableObject, ISheetRow
{
    public string Group => "";
    public string Label => entry.Variable.Name;
    public string[] Keys => [Label, entry.Label];
    /// <summary>この変数を使っている種類。M(n) なら M。</summary>
    public string Kind => entry.Prefix.Length > 0 ? entry.Prefix : entry.FbType.Length > 0 ? "FB" : entry.IsLabel ? "ラベル" : "全体";

    public string Value
    {
        get => entry.ValueText;
        set
        {
            if (value == Value) return;
            entry.SetValue(value ?? "", series());
            changed();
        }
    }

    public string Get(string column) => column switch { nameof(Value) => Value, nameof(Kind) => Kind, _ => Label };
    public void Set(string column, string text) { if (column == nameof(Value)) Value = text; }
    public void Refresh() => OnPropertyChanged(nameof(Value));
}
