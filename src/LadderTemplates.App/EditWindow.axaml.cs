using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LadderTemplates.Core;

namespace LadderTemplates.App;

public partial class EditWindow : Window
{
    private string _original = "";
    private bool _closing;

    public EditWindow()
    {
        InitializeComponent();
        SideBySide.FitToScreen(this);
        SideBySide.Fit(LadderScroll, LadderZoom, Ladder);
        _ = new SideBySide(Panes, Left, Splitter, Side, SideHost, TabHost, LadderPane, Tabs, LadderTab, InputTab);
        SetUpStatementBox();
        LabelSheet.PasteText = text => Vm.PasteLabels(text, CopiedElements());
        MemberSheet.PasteText = text => Vm.PasteMembers(text, CopiedElements());
        // 入力欄が Ctrl+V を処理する前に受け取る。ラダー以外 (普通の文字) は、いつもどおり入力欄に貼り付ける
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.V || e.KeyModifiers != KeyModifiers.Control || !GxClipboard.HasLadder) return;
            e.Handled = true;
            Paste();
        }, RoutingStrategies.Tunnel);
        KeyDown += (_, e) => { if (e.Key == Key.F1) ShowHelp(); };
        Opened += (_, _) =>
        {
            _original = Snapshot();
            // 開いているタブのチェックを外したら、最初のタブに戻す
            Vm.PropertyChanged += (_, _) => { if (Tabs.SelectedItem is TabItem { IsVisible: false }) Tabs.SelectedIndex = 0; };
        };
        Closing += async (_, e) =>
        {
            if (!_closing) EndStatement(commit: true);
            if (_closing || Snapshot() == _original) return;
            e.Cancel = true;
            if (!await Dialogs.Confirm(this, "確認", "変更を保存せずに閉じますか?", "保存せずに閉じる")) return;
            _closing = true;
            Close(null);
        };
    }

    private EditViewModel Vm => (EditViewModel)DataContext!;

    private string Snapshot() => string.Join('\0',
        [Vm.Name, Vm.Category, Vm.Description, Vm.Links, Vm.Body, Vm.DefinitionText, .. Vm.Rows.SelectMany(r => new[] { r.Label, r.Device, r.Comment })]);

    /// <summary>GX Works3 のラベルの画面でコピーした、行ごとの要素のコメント。</summary>
    private List<Dictionary<int, string>>? CopiedElements() => GxClipboard.Read(this, LabelElements.RowFormat) is { } data ? LabelElements.ParseRows(data) : null;

    private static void ShowHelp() => HelpWindow.Open("テンプレートを登録する");
    private void Help_Click(object? sender, RoutedEventArgs e) => ShowHelp();

    private void Paste_Click(object? sender, RoutedEventArgs e) => Paste();

    private async void Paste()
    {
        EndStatement(commit: true);
        try
        {
            var formats = GxClipboard.Read(this);
            _ = new ClipLadder(formats); // 置き換えを聞く前に、読めることを確かめる
            if (Vm.Body.Trim().Length > 0 &&
                !await Dialogs.Confirm(this, "貼り付け", "いまの回路を、コピーした回路で置き換えます。同じ番号のデバイスのコメントは残ります。" + (InstructionList.Parse(Vm.Body).Any(l => l.IsStatement) ? "\n注意: いまの行間ステートメントは、コピーした回路のものに置き換わります。" : ""), "置き換える")) return;
            Vm.PasteClip(formats);
        }
        catch (Exception ex) { await Dialogs.Message(this, "貼り付けできませんでした", ex.Message); }
    }

    private void Convert_Click(object? sender, RoutedEventArgs e) => Vm.ConvertDevices();

    private async void Sheet_Edited()
    {
        if (Vm.ApplyEdits() is { } error) await Dialogs.Message(this, "表の入力", error);
    }

    private void Rows_Reordered(List<ISheetRow> rows) => Vm.ReorderRows(rows);
    private void Labels_Reordered(List<ISheetRow> rows) => Vm.ReorderLabels(rows);
    private void Members_Reordered(List<ISheetRow> rows) => Vm.ReorderMembers(rows);
    private void Labels_Edited() => Vm.LabelsEdited();
    private void AddLabel() => Vm.AddLabel();
    private void DeleteLabels(List<ISheetRow> rows) => Vm.DeleteLabels(rows);
    private void AddMember() => Vm.AddMember();
    private void DeleteMembers(List<ISheetRow> rows) => Vm.DeleteMembers(rows);
    /// <summary>登録済みの構造体の一覧を、ボタンの下に出す。</summary>
    private async void PickStruct_Click(object? sender, RoutedEventArgs e)
    {
        var found = Vm.Registered();
        if (found.Count == 0) { await Dialogs.Message(this, "登録済みの構造体", "ほかのテンプレートに、まだ使っていない構造体はありません。"); return; }
        var menu = new MenuFlyout();
        foreach (var (name, text) in found)
        {
            var item = new MenuItem { Header = new TextBlock { Text = text } }; // 文字のまま渡すと、_ が消える
            item.Click += (_, _) => Vm.PickStruct(name);
            menu.Items.Add(item);
        }
        menu.ShowAt((Control)sender!);
    }
    private void AddStruct_Click(object? sender, RoutedEventArgs e) => Vm.AddStruct();
    private void DeleteStruct_Click(object? sender, RoutedEventArgs e) => Vm.DeleteStruct();
    /// <summary>ラダー図の回路をダブルクリックして、その上にステートメントを直接入力する。</summary>
    private void SetUpStatementBox()
    {
        StatementBox.LineHeight = LadderView.StatementHeight;
        var pressed = -1;
        Ladder.PointerPressed += (_, e) =>
        {
            if (e.ClickCount != 1) return;
            // 入力中の別の回路が確定すると図がずれるので、どの回路かは1回目のクリックで決める
            pressed = Ladder.CircuitAt(e.GetPosition(Ladder).Y);
            EndStatement(commit: true);
        };
        Ladder.DoubleTapped += (_, _) =>
        {
            if (Vm.StartStatement(pressed) is not { } text) return;
            StatementBox.Text = text;
            PlaceStatementBox(pressed);
            StatementBox.IsVisible = true;
            StatementBox.Focus();
            StatementBox.CaretIndex = text.Length;
        };
        StatementBox.TextChanged += (_, _) =>
        {
            if (!Vm.IsEditingStatement) return;
            Vm.PreviewStatement((StatementBox.Text ?? "").ReplaceLineEndings("\n"));
            PlaceStatementBox(pressed);
        };
        StatementBox.LostFocus += (_, _) => { if (StatementBox.ContextFlyout?.IsOpen != true) EndStatement(commit: true); };
        StatementBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape && (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift))) return;
            e.Handled = true;
            EndStatement(commit: e.Key == Key.Enter);
        }, RoutingStrategies.Tunnel);
    }

    private void PlaceStatementBox(int circuit)
    {
        var area = Ladder.StatementArea(circuit);
        StatementBox.Margin = new(area.X, area.Y, 0, 0);
        StatementBox.Width = area.Width;
        StatementBox.Height = area.Height * ((StatementBox.Text ?? "").ReplaceLineEndings("\n").Count(c => c == '\n') + 1);
    }

    private void EndStatement(bool commit)
    {
        if (!Vm.IsEditingStatement) return;
        Vm.EndStatement(commit);
        StatementBox.IsVisible = false;
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        EndStatement(commit: true);
        if (Vm.TryBuild(out var error) is not { } t) { await Dialogs.Message(this, "保存できません", error); return; }
        if (await StructWindow.Ask(this, "構造体の確認", "この構造体は、ほかのテンプレートでも使っています。どちらの内容にそろえるか選んでください。選んだ内容が、その構造体を使うすべてのテンプレートに入ります。\nこのテンプレートだけを変えたいときは、「編集に戻る」を押して、構造体に別の名前を付けてください。",
            "選んだ内容で保存", "編集に戻る", StructChoice.ForEdited(Vm.StructConflicts(t), t)) is not { } structs) return;
        Vm.ChosenStructs = structs;
        _closing = true;
        Close(t);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
