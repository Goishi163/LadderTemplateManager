using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>エクスポートとインポートの一覧の1行。どうするかを1つ選ぶ。</summary>
public partial class TransferRow(LadderTemplate template, string state, string[] options, LadderTemplate? current = null) : ObservableObject
{
    public const string Write = "書き出す", DontWrite = "書き出さない";
    public const string Add = "追加する", Rename = "別の名前で追加", Overwrite = "上書きする", Skip = "読み込まない";

    public LadderTemplate Template { get; } = template;
    /// <summary>重なっている、いまのテンプレート。</summary>
    public LadderTemplate? Current { get; } = current;
    public string Name => Template.Name;
    public List<TemplateTag> Tags { get; } = TemplateTag.Of(template);
    public string Category => Template.Category.Length > 0 ? Template.Category : "(分類なし)";
    public string State { get; } = state;
    public string[] Options { get; } = options;
    [ObservableProperty] private string _choice = options[0];

    public static TransferRow ForImport(ImportItem i) => i.State switch
    {
        ImportState.New => new(i.Template, "新しい", [Add, Skip]),
        ImportState.Variant => new(i.Template, "使うものが違う", [Add, Overwrite, Skip], i.Current),
        ImportState.Same => new(i.Template, "同じものがある", [Skip, Rename], i.Current),
        _ => new(i.Template, "内容が違う", [Rename, Overwrite, Skip], i.Current),
    };
}

public partial class TransferWindow : Window
{
    private readonly List<TransferRow> _rows = [];

    public TransferWindow() => InitializeComponent();

    public TransferWindow(string title, string guide, string ok, List<TransferRow> rows, string allLabel, List<TransferRow> bulk) : this()
    {
        Title = title;
        Guide.Text = guide;
        Ok.Content = ok;
        List.ItemsSource = _rows = rows;
        AllLabel.Text = allLabel;
        AllPanel.IsVisible = bulk.Count > 1;
        // まとめて変えるボタンは、選べる行だけに効く
        AllButtons.ItemsSource = bulk.SelectMany(r => r.Options).Distinct().Select(o =>
        {
            var b = new Button { Content = o };
            b.Click += (_, _) => { foreach (var r in bulk) r.Choice = o; };
            return b;
        }).ToList();
        foreach (var r in rows) r.PropertyChanged += (_, _) => Refresh();
        Refresh();
    }

    private void Refresh() => Ok.IsEnabled = _rows.Any(r => r.Choice is not (TransferRow.Skip or TransferRow.DontWrite));
    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(true);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
