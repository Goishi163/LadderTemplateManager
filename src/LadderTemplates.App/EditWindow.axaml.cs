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
        SetUpStatementBox();
        LabelSheet.PasteText = text => Vm.PasteLabels(text);
        MemberSheet.PasteText = text => Vm.PasteMembers(text);
        // 入力欄が Ctrl+V を処理する前に受け取る。ラダー以外 (普通の文字) は、いつもどおり入力欄に貼り付ける
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.V || e.KeyModifiers != KeyModifiers.Control || !GxClipboard.HasLadder) return;
            e.Handled = true;
            Paste();
        }, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            _original = Snapshot();
            // 開いているタブのチェックを外したら、ラダーに戻す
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
        [Vm.Name, Vm.Category, Vm.Description, Vm.Body, Vm.DefinitionText, .. Vm.Rows.SelectMany(r => new[] { r.Label, r.Device, r.Comment })]);

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        EndStatement(commit: true);
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "GX Works3からエクスポートしたCSV",
                FileTypeFilter = [new("CSV") { Patterns = ["*.csv"] }],
            });
            if (files.Count == 0) return;
            if (Vm.Body.Trim().Length > 0 &&
                !await Dialogs.Confirm(this, "CSVの取り込み", "いまのニモニックを、CSVの内容で置き換えます。", "置き換える")) return;
            await using var s = await files[0].OpenReadAsync();
            using var m = new MemoryStream();
            await s.CopyToAsync(m);
            Vm.ImportCsv(m.ToArray());
        }
        catch (Exception ex) { await Dialogs.Message(this, "CSVを取り込めませんでした", ex.Message); }
    }

    private void Paste_Click(object? sender, RoutedEventArgs e) => Paste();

    private async void Paste()
    {
        EndStatement(commit: true);
        try
        {
            var formats = GxClipboard.Read(this);
            _ = new ClipLadder(formats); // 置き換えを聞く前に、読めることを確かめる
            if (Vm.Body.Trim().Length > 0 &&
                !await Dialogs.Confirm(this, "貼り付け", "いまの回路を、コピーした回路で置き換えます。", "置き換える")) return;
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
    private void AddStruct_Click(object? sender, RoutedEventArgs e) => Vm.AddStruct();
    private void DeleteStruct_Click(object? sender, RoutedEventArgs e) => Vm.DeleteStruct();
    private void ImportLabels_Click(object? sender, RoutedEventArgs e) => ImportDefinitions(l => Vm.MergeLabels(l));
    private void ImportMembers_Click(object? sender, RoutedEventArgs e) => ImportDefinitions(l => Vm.MergeMembers(l));

    private async void ImportDefinitions(Action<List<LabelDefinition>> merge)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            { Title = "GX Works3のラベルか構造体の画面からエクスポートしたCSV", FileTypeFilter = [new("CSV") { Patterns = ["*.csv"] }] });
            if (files.Count == 0) return;
            await using var s = await files[0].OpenReadAsync();
            using var m = new MemoryStream();
            await s.CopyToAsync(m);
            merge(LabelTable.ReadCsv(m.ToArray()));
        }
        catch (Exception ex) { await Dialogs.Message(this, "CSVを取り込めませんでした", ex.Message); }
    }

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
        _closing = true;
        Close(t);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
