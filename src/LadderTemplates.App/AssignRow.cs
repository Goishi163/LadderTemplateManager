using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>「実デバイスの割り付け」の表の1行。</summary>
public class AssignRow(AssignEntry entry, Func<AssignEntry, string> comment, Action changed) : ObservableObject, ISheetRow
{
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#B3261E")),
        Orange = new SolidColorBrush(Color.Parse("#8A5A00")), Gray = new SolidColorBrush(Color.Parse("#555"));

    public AssignEntry Entry => entry;
    public string Group => entry.StructName.Length > 0 ? $"構造体のラベル {entry.Root}" : "ラベル";
    public string[] Keys => [Name];
    public string Name => entry.Name;
    public string DataType => entry.DataType.Length > 0 ? entry.DataType : entry.Kind.Name.Length > 0 ? entry.Kind.Name + "(推定)" : "不明";
    public string Comment => comment(entry);
    public string Status => entry.Error.Length > 0 ? entry.Error : entry.Status;
    public IBrush StatusBrush => entry.Error.Length > 0 ? Red : entry.IsWarning ? Orange : Gray;

    public string Device
    {
        get => entry.Device;
        set
        {
            if (value == entry.Device) return;
            entry.Typed = string.IsNullOrWhiteSpace(value) ? null : value;
            changed();
        }
    }

    public bool CanEdit(string column) => column == nameof(Device);
    public string Get(string column) => column switch { nameof(Device) => Device, nameof(DataType) => DataType, nameof(Comment) => Comment, _ => Name };
    public void Set(string column, string text) { if (column == nameof(Device)) Device = text; }
    public void Refresh() => OnPropertyChanged("");
}

/// <summary>「まとめて割り付け」の1つの種類。</summary>
public class StartRow(AssignStart start, Action changed) : ObservableObject
{
    public AssignStart Start => start;
    public string Title => start.Kind switch
    {
        "T" => "タイマ", "C" => "カウンタ", "ST" => "積算タイマ", "LT" => "ロングタイマ", "LC" => "ロングカウンタ", "LST" => "ロング積算タイマ", _ => start.Kind,
    };
    public string Example => start.IsAuto ? "自動" : "例: " + (start.Kind switch { "ビット" => "M100", "ワード" => "D100", _ => start.Kind + "0" });
    public string Value { get => start.Typed; set { if (value != start.Typed) { start.Typed = value ?? ""; changed(); } } }
    public string Note => start.Error.Length > 0 ? start.Error : start.IsAuto && start.Range.Length > 0 ? $"変換表の続き: {start.Range}" : start.Range;
    public IBrush NoteBrush => start.Error.Length > 0 ? Brushes.Firebrick : Brushes.DimGray;
    public void Refresh() { OnPropertyChanged(nameof(Example)); OnPropertyChanged(nameof(Note)); OnPropertyChanged(nameof(NoteBrush)); }
}
