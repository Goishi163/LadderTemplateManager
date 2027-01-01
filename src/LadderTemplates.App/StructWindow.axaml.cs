using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>構造体の定義の候補。</summary>
/// <param name="definition">選ぶ定義。「あとで決める」なら null</param>
public partial class StructOption(string group, string title, string detail, StructDefinition? definition) : ObservableObject
{
    public string Group => group;
    public string Title => title;
    public string Detail => detail;
    public StructDefinition? Definition => definition;
    [ObservableProperty] private bool _isChosen;
}

/// <summary>中身の違う同じ名前の構造体1つと、どれを使うか。</summary>
public class StructChoice
{
    public string Title { get; }
    public List<StructOption> Options { get; } = [];
    public StructDefinition? Chosen => Options.FirstOrDefault(o => o.IsChosen)?.Definition;

    private StructChoice(StructConflict c, Func<StructVersion, string> title, StructVersion basis, string basisName, bool canPostpone, LadderTemplate? edited = null)
    {
        Title = $"構造体 {c.Name}";
        var group = Guid.NewGuid().ToString("N");
        foreach (var v in c.Versions)
        {
            var changed = c.Versions.Where(o => o != v).SelectMany(o => o.Users).ToList();
            var others = edited == null ? changed : changed.Where(t => t != edited).ToList();
            var detail = (edited != null && !v.Users.Contains(edited) ? "いま編集した、この構造体の内容は使いません。" : "")
                + (others.Count > 0 ? $"選ぶと変わるテンプレート: {Names(others)}" : "");
            if (v != basis) detail = $"{basisName}との違い\n{StructLibrary.Difference(basis.Definition, v.Definition)}\n{detail}";
            Options.Add(new(group, title(v), detail, v.Definition));
        }
        if (canPostpone) Options.Add(new(group, "あとで決める", "テンプレートごとに違うままにします。次に起動したときに、もう一度確認します。", null));
        (canPostpone ? Options[^1] : Options[0]).IsChosen = true;
    }

    private static string Names(IEnumerable<LadderTemplate> t) => string.Join("、", t.Select(x => x.FullName).Distinct());

    /// <summary>登録済みのテンプレートどうしで違うとき。勝手に選ばず、決めるまでそのままにする。</summary>
    public static List<StructChoice> ForRegistered(IEnumerable<StructConflict> conflicts) =>
        conflicts.Select(c => new StructChoice(c, v => $"{Names(v.Users)} の内容に合わせる", c.Versions[0], "1つ目", canPostpone: true)).ToList();

    /// <summary>編集した内容が、ほかのテンプレートと違うとき。</summary>
    public static List<StructChoice> ForEdited(IEnumerable<StructConflict> conflicts, LadderTemplate edited) =>
        ForAdded(conflicts, [edited], "いま編集した内容にする", "登録済みの内容を使う", addedFirst: true, edited);

    /// <summary>読み込むファイルの内容が、いまのテンプレートと違うとき。</summary>
    public static List<StructChoice> ForImport(IEnumerable<StructConflict> conflicts, IReadOnlyCollection<LadderTemplate> incoming) =>
        ForAdded(conflicts, incoming, "ファイルの内容にする", "登録済みの内容を使う", addedFirst: false);

    private static List<StructChoice> ForAdded(IEnumerable<StructConflict> conflicts, IReadOnlyCollection<LadderTemplate> added, string addedTitle, string title, bool addedFirst, LadderTemplate? edited = null) =>
        conflicts.Select(c =>
        {
            bool IsAdded(StructVersion v) => v.Users.All(added.Contains);
            var sorted = c with { Versions = c.Versions.OrderBy(v => IsAdded(v) != addedFirst).ToList() };
            var basis = sorted.Versions.FirstOrDefault(v => !IsAdded(v)) ?? sorted.Versions[0];
            // 同じ側に何通りもあるときは、どのテンプレートのものかも書く
            string Title(StructVersion v) => (IsAdded(v) ? addedTitle : title) + (c.Versions.Count(o => IsAdded(o) == IsAdded(v)) > 1 ? $" ({Names(v.Users)} のもの)" : "");
            return new StructChoice(sorted, Title, basis, IsAdded(basis) ? "1つ目" : "登録済みの内容", canPostpone: false, edited);
        }).ToList();
}

/// <summary>同じ名前で中身の違う構造体を、どれにそろえるか選ぶ画面。</summary>
public partial class StructWindow : Window
{
    private readonly List<StructChoice> _choices = [];

    public StructWindow() => InitializeComponent();

    private StructWindow(string title, string guide, string ok, string cancel, List<StructChoice> choices) : this()
    {
        (Title, Guide.Text, Ok.Content, No.Content) = (title, guide, ok, cancel);
        List.ItemsSource = _choices = choices;
        foreach (var o in choices.SelectMany(c => c.Options)) o.PropertyChanged += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>選んだ定義を返す。やめたら null。違うものがなければ、画面を出さずに空を返す。</summary>
    public static async Task<List<StructDefinition>?> Ask(Window owner, string title, string guide, string ok, string cancel, List<StructChoice> choices) =>
        choices.Count == 0 ? [] : await new StructWindow(title, guide, ok, cancel, choices).ShowDialog<List<StructDefinition>?>(owner);

    private void Refresh() => Ok.IsEnabled = _choices.Any(c => c.Chosen != null);
    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(_choices.Select(c => c.Chosen).OfType<StructDefinition>().ToList());
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
