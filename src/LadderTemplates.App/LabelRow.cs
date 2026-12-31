using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>ラベルの表と、構造体のメンバの表の1行。列は GX Works3 のラベルエディタと同じ。</summary>
/// <param name="linked">回路で使っているラベル。名前はデバイスの表で変える。</param>
/// <param name="use">使う画面。割付けだけを変えられる。</param>
public class LabelRow(LabelDefinition d, bool linked, bool use = false) : ObservableObject, ISheetRow
{
    public LabelDefinition Definition => d;
    public string Group => "";
    public string[] Keys => [Name];
    public string Name { get => d.Name; set => Set(nameof(Name), value); }
    public string DataType { get => d.DataType; set => Set(nameof(DataType), value); }
    public string Class { get => d.Class; set => Set(nameof(Class), value); }
    public string Device { get => d.Device; set => Set(nameof(Device), value); }
    public string Initial { get => d.Initial; set => Set(nameof(Initial), value); }
    public string Constant { get => d.Constant; set => Set(nameof(Constant), value); }
    public string Comment { get => d.Comment; set => Set(nameof(Comment), value); }

    public bool CanEdit(string column) => use ? column == nameof(Device) && d.IsGlobal : column != nameof(Name) || !linked;

    public string Get(string column) => column switch
    {
        nameof(DataType) => DataType, nameof(Class) => Class, nameof(Device) => Device, nameof(Initial) => Initial,
        nameof(Constant) => Constant, nameof(Comment) => Comment, _ => Name,
    };

    public void Set(string column, string text)
    {
        text = (text ?? "").Trim();
        switch (column)
        {
            case nameof(DataType): d.DataType = text; break;
            case nameof(Class): d.Class = text.ToUpperInvariant(); break;
            case nameof(Device): d.Device = text; break;
            case nameof(Initial): d.Initial = text; break;
            case nameof(Constant): d.Constant = text; break;
            case nameof(Comment): d.Comment = text; break;
            default: d.Name = text; break;
        }
        OnPropertyChanged(column);
    }

    public void Refresh() => OnPropertyChanged("");
}

/// <summary>登録の画面の「FB」のタブの1行。回路から読んで見せるだけで、書き換えない。</summary>
public class FbRow(string type, string instance, string inputs, string outputs) : ISheetRow
{
    public string Group => "";
    public string[] Keys => [Instance];
    public string Type => type;
    public string Instance => instance;
    public string Inputs => inputs;
    public string Outputs => outputs;
    public bool CanEdit(string column) => false;
    public string Get(string column) => column switch { nameof(Type) => Type, nameof(Inputs) => Inputs, nameof(Outputs) => Outputs, _ => Instance };
    public void Set(string column, string text) { }
}

/// <summary>登録の画面で選ぶ構造体。</summary>
public class StructItem(StructDefinition d) : ObservableObject
{
    public StructDefinition Definition => d;
    public string Name { get => d.Name; set { d.Name = value; OnPropertyChanged(); } }
}

/// <summary>使う画面の「構造体」のタブの1行。見せるだけで、書き換えない。</summary>
public record StructRow(string Group, string Name, string DataType, string Class, string Initial, string Constant, string Comment) : ISheetRow
{
    public string[] Keys => [Name];
    public string Get(string column) => column switch
    {
        nameof(DataType) => DataType, nameof(Class) => Class, nameof(Initial) => Initial, nameof(Constant) => Constant, nameof(Comment) => Comment, _ => Name,
    };
    public void Set(string column, string text) { }
    public bool CanEdit(string column) => false;
}

/// <summary>登録の画面の「要素のコメント」のタブの1行。</summary>
public class ElementRow(LabelDefinition label, string group, int index) : ObservableObject, ISheetRow
{
    public LabelDefinition Definition => label;
    public string Group => group;
    public string Name => $"{label.Name}[{index}]";
    public string[] Keys => [Name];
    public string Comment { get => label.GetElement(index); set => Set(nameof(Comment), value); }
    public string Get(string column) => column == nameof(Comment) ? Comment : Name;
    public bool CanEdit(string column) => column == nameof(Comment);
    public void Set(string column, string text)
    {
        if (column != nameof(Comment)) return;
        label.SetElement(index, (text ?? "").Trim());
        OnPropertyChanged(column);
    }
    public void Refresh() => OnPropertyChanged("");
}

/// <summary>GX Works3 の「ラベルコメント」ウィンドウへ渡す、1つの配列の要素のコメント。</summary>
/// <param name="IsStruct">構造体のメンバ</param>
/// <param name="First">貼り付けるときに選ぶ行</param>
/// <param name="Place">どの画面で選んだラベルか</param>
public record ElementCopy(string Title, bool IsStruct, string First, string Place, List<string> Comments);

/// <summary>使う画面の「コピー」のボタン1つ分。</summary>
public class DefinitionCopy(string title, List<LabelDefinition> labels, bool global, bool isStruct = false)
{
    public bool IsStruct => isStruct;
    public string Title { get; } = title;
    public string ButtonText => Title + "をコピー";
    public List<LabelDefinition> Labels { get; set; } = labels;
    public bool Global { get; set; } = global;
}
