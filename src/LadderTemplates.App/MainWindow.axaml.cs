using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LadderTemplates.Core;

namespace LadderTemplates.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SideBySide.FitToScreen(this);
        SideBySide.Fit(LadderScroll, LadderZoom, Ladder);
        var side = new SideBySide(Panes, Left, Splitter, Side, SideHost, TabHost, LadderScroll, Tabs, LadderTab, InputTab, AssignTab);
        void Arrange()
        {
            // ラダーを並べるときは2つの表を上下に、並べないときは左右に置く
            var stacked = side.IsWide && !side.HidesLadder;
            Inputs.RowDefinitions = new(stacked ? "2*,8,3*" : "*");
            Inputs.ColumnDefinitions = new(stacked ? "*" : "250,12,*");
            Grid.SetRow(DeviceSheet, stacked ? 2 : 0);
            Grid.SetColumn(DeviceSheet, stacked ? 0 : 2);
            TableButton.IsVisible = LadderButton.IsVisible = side.IsWide; // 並べないときはタブで切り替えるので、隠す必要がない
        }
        side.WideChanged += Arrange;
        _ = new TreeDrag(Tree, DropLine, n => Vm.Siblings(n), (node, index) => Move(() =>
        {
            if (index is { } i) Vm.MoveTo(node, i);
            else Vm.Status = "並べ替えは、同じ分類の中だけでできます。別の分類へ移すときは、「編集」で「分類」を書き換えてください。";
        }));
        Tree.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != Avalonia.Input.KeyModifiers.Alt || e.Key is not (Avalonia.Input.Key.Up or Avalonia.Input.Key.Down)) return;
            e.Handled = true;
            Move(() => Vm.MoveSelected(e.Key == Avalonia.Input.Key.Up ? -1 : 1));
        }, RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.F1) HelpWindow.Open();
            else if (e is { Key: Avalonia.Input.Key.P, KeyModifiers: Avalonia.Input.KeyModifiers.Control } && Vm.HasSelection) { e.Handled = true; Print_Click(null, e); }
        };
        Opened += (_, _) => { if (Vm.UseDevices) Tabs.SelectedItem = AssignTab; }; // 起動したときに選ばれているテンプレートの分
        Opened += async (_, _) => { if (Vm.StartupMessage.Length > 0) await Dialogs.Message(this, "テンプレートの保存場所", Vm.StartupMessage); await UnifyStructs(); };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            void UpdateView() { (side.HidesLeft, side.HidesLadder) = (vm.HidesTable, vm.HidesLadder); Arrange(); }
            UpdateView();
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(vm.HidesTable) or nameof(vm.HidesLadder)) UpdateView();
                if (e.PropertyName == nameof(vm.UseDevices) && vm.UseDevices) Tabs.SelectedItem = AssignTab;
                else if (Tabs.SelectedItem is TabItem { IsVisible: false }) Tabs.SelectedIndex = 0;
            };
        };
    }

    private MainViewModel Vm => (MainViewModel)DataContext!;

    /// <summary>同じ名前で中身の違う構造体が登録されていれば、どれにそろえるかを聞く。</summary>
    private Task UnifyStructs() => Guard(async () =>
    {
        var chosen = await StructWindow.Ask(this, "構造体の確認",
            "同じ名前の構造体は、すべてのテンプレートで共通の定義として使います。次の構造体は、テンプレートによって内容が違います。どの内容にそろえるか選んでください。\n元のファイルは、テンプレートのフォルダの中の「控え」に残します。",
            "選んだ内容にそろえる", "あとで", StructChoice.ForRegistered(StructLibrary.Conflicts(Vm.AllTemplates)));
        if (chosen is { Count: > 0 }) Vm.UnifyStructs(chosen);
    });

    /// <summary>ファイル操作などの失敗でアプリを落とさず、画面に出す。</summary>
    private async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) { await Dialogs.Message(this, "エラー", e.Message); }
    }

    private async void CopyClip_Click(object? sender, RoutedEventArgs e) => await Guard(() =>
    {
        GxClipboard.Write(this, Vm.BuildClip());
        Vm.Status = "コピーしました。GX Works3のラダーエディタで、貼り付ける場所を選んでCtrl+Vを押してください。"
            + (Vm.DeviceComments().Count > 0 ? "デバイスコメントも登録されます。「破棄しますか？」と聞かれたら、「いいえ」で前からあるコメントが残ります。" : "");
        return Task.CompletedTask;
    });

    /// <summary>番号が続く範囲ごとに、1回ずつコピーする。範囲が1つでも、どこへ貼り付けるかがわかるようメニューに出す。</summary>
    private void CopyDeviceComments_Click(object? sender, RoutedEventArgs e)
    {
        var ranges = Vm.DeviceComments();
        if (ranges.Count == 0) { Vm.Status = "コピーするコメントがありません。"; return; }
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var range in ranges)
        {
            var item = new MenuItem { Header = $"{range.Title}  ({range.Comments.Count}個)" };
            item.Click += async (_, _) => await Guard(async () =>
            {
                await Clipboard!.SetTextAsync(range.Text);
                Vm.Status = $"{range.Title}のコメントを{range.Comments.Count}個コピーしました。GX Works3の共通デバイスコメントで、デバイス名に{range.First}を入れて表示し、"
                    + $"{range.First}のコメントの欄を選んでCtrl+Vを押してください。";
            });
            menu.Items.Add(item);
        }
        menu.ShowAt((Control)sender!);
    }

    /// <summary>一覧を並べ替え、動かしたものが見えるようにする。</summary>
    private async void Move(Action action) => await Guard(() =>
    {
        var focused = Tree.IsKeyboardFocusWithin;
        action();
        if (Vm.SelectedNode is { } n) Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Tree.TreeContainerFromItem(n) is not { } c) return;
            c.BringIntoView(new(0, 0, 1, 32));
            if (focused) c.Focus(); // 続けて Alt+↑↓ を押せるように、行に戻す
        }, Avalonia.Threading.DispatcherPriority.Loaded);
        return Task.CompletedTask;
    });

    private void ExpandAll_Click(object? sender, RoutedEventArgs e) => Vm.ExpandAll(true);
    private void CollapseAll_Click(object? sender, RoutedEventArgs e) => Vm.ExpandAll(false);
    private void MoveUp_Click(object? sender, RoutedEventArgs e) => Move(() => Vm.MoveSelected(-1));
    private void MoveDown_Click(object? sender, RoutedEventArgs e) => Move(() => Vm.MoveSelected(1));
    private void ResetOrder_Click(object? sender, RoutedEventArgs e) => Move(Vm.ResetOrder);
    private void Help_Click(object? sender, RoutedEventArgs e) => HelpWindow.Open();
    private void ToggleList_Click(object? sender, RoutedEventArgs e) => Vm.HidesList = !Vm.HidesList;
    private void ToggleTable_Click(object? sender, RoutedEventArgs e) => Vm.HidesTable = !Vm.HidesTable;
    private void ToggleLadder_Click(object? sender, RoutedEventArgs e) => Vm.HidesLadder = !Vm.HidesLadder;
    private void AddReplace_Click(object? sender, RoutedEventArgs e) => Vm.AddReplace();

    /// <summary>分類は、名前を押しても開閉する。</summary>
    private void Category_Tapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is CategoryNode n) n.IsExpanded = !n.IsExpanded;
    }

    private async void CopyDefinition_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        if ((sender as Control)?.DataContext is not DefinitionCopy d) return;
        await Clipboard!.SetTextAsync(CommentTable.ToExcel(LabelTable.ToRows(d.Labels, d.Global)));
        Vm.Status = $"{d.Title}を{d.Labels.Count}行コピーしました。GX Works3の{(d.Global ? "グローバルラベル" : d.IsStruct ? "構造体" : "ローカルラベル")}の画面を詳細表示にして、"
            + "空の行のラベル名を選んでCtrl+Vを押してください。" + (d.Labels.Any(l => LabelElements.Comments(l).Count > 0) ? "配列の要素のコメントは、その後に「要素のコメントをコピー」で渡します。" : "");
    });

    /// <summary>GX Works3 の「ラベルコメント」ウィンドウは、選んだ行から下へ順に貼り付けるので、配列ごとにコピーする。</summary>
    private void CopyElements_Click(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var copy in Vm.ElementCopies((sender as Control)?.Tag != null))
        {
            var item = new MenuItem { Header = $"{copy.Title}  ({copy.Comments.Count(c => c.Length > 0)}個)" };
            item.Click += async (_, _) => await Guard(() =>
            {
                GxClipboard.Write(this, [new() { Name = LabelElements.CommentFormat, Data = LabelElements.ToClip(copy.Comments) },
                    GxClipboard.Text(CommentTable.ToExcel(copy.Comments.Select(c => new[] { c })))]);
                Vm.Status = $"{copy.Title}の要素のコメントをコピーしました。GX Works3の{copy.Place}でラベルを選び、[表示]→[ドッキングウィンドウ]→[ラベルコメント]で、"
                    + $"{copy.First}のコメントの欄を選んでCtrl+Vを押してください。";
                return Task.CompletedTask;
            });
            menu.Items.Add(item);
        }
        menu.ShowAt((Control)sender!);
    }

    private void Sheet_Edited() => Vm.Regroup();

    private async void New_Click(object? sender, RoutedEventArgs e) => await Edit(new LadderTemplate { Category = Vm.CurrentCategory });

    private async void Edit_Click(object? sender, RoutedEventArgs e) => await Edit(Vm.Selected!.Template);

    private async void Duplicate_Click(object? sender, RoutedEventArgs e)
    {
        var copy = Vm.Selected!.Template.Copy(Guid.NewGuid().ToString("N"));
        copy.Name += " のコピー";
        await Edit(copy);
    }

    private Task Edit(LadderTemplate template) => Guard(async () =>
    {
        var vm = new EditViewModel(template, Vm.Settings, Vm.AllTemplates) { Categories = Vm.Categories };
        if (await new EditWindow { DataContext = vm }.ShowDialog<LadderTemplate?>(this) is not { } saved) return;
        Vm.SaveEdited(saved, vm.ChosenStructs);
    });

    private async void Delete_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var t = Vm.Selected!.Template;
        if (!await Dialogs.Confirm(this, "テンプレートの削除", $"「{t.FullName}」を削除します。元に戻せません。", "削除する")) return;
        Vm.Store.Delete(t);
        Vm.Reload(null);
    });

    private static FilePickerFileType FileType => new("ラダーテンプレート") { Patterns = ["*" + TemplateExchange.Extension] };

    private async void Export_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var rows = Vm.Templates.Select(t => new TransferRow(t, "", [TransferRow.Write, TransferRow.DontWrite])).ToList();
        if (!await new TransferWindow("テンプレートのエクスポート", "テンプレートを1つのファイルにまとめます。変数、コメント、ステートメントも入ります。",
            "ファイルに保存", rows, "まとめて変える:", rows).ShowDialog<bool>(this)) return;
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = "テンプレートのエクスポート", SuggestedFileName = $"ラダーテンプレート_{DateTime.Now:yyyyMMdd}{TemplateExchange.Extension}",
            DefaultExtension = TemplateExchange.Extension[1..], FileTypeChoices = [FileType], ShowOverwritePrompt = true,
        });
        if (file == null) return;
        var chosen = rows.Where(r => r.Choice == TransferRow.Write).Select(r => r.Template).ToList();
        var data = TemplateExchange.Export(chosen, Vm.Settings.Series, Vm.Order.For(chosen));
        await using (var s = await file.OpenWriteAsync())
        {
            s.SetLength(0); // 前のファイルの方が長いと、後ろに古い内容が残るため
            await s.WriteAsync(data);
        }
        Vm.Status = $"{chosen.Count}件のテンプレートを保存しました: {file.Name}";
    });

    private async void Import_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "テンプレートのインポート", FileTypeFilter = [FileType] });
        if (files.Count == 0) return;
        using var m = new MemoryStream();
        await using (var s = await files[0].OpenReadAsync()) await s.CopyToAsync(m);
        var (items, series) = Vm.ReadImport(m.ToArray());
        if (items.Count == 0) { await Dialogs.Message(this, "インポート", "ファイルにテンプレートが入っていません。"); return; }
        var rows = items.Select(TransferRow.ForImport).ToList();
        var guide = "読み込むテンプレートを確認してください。今あるテンプレートは、「上書きする」を選んだものだけが置き換わります。";
        if (series != Vm.Settings.Series)
            guide += $"\n注意: このファイルは{(series == PlcSeries.IqF ? "iQ-F (X/Yは8進数)" : "iQ-R (X/Yは16進数)")}の設定で作られています。今の設定と違うので、X/Yの番号を確認してください。";
        if (!await new TransferWindow("テンプレートのインポート", guide, "読み込む", rows,
            "内容が違うものをまとめて変える:", rows.Where((_, i) => items[i].State == ImportState.Conflict).ToList()).ShowDialog<bool>(this)) return;
        var incoming = rows.Select(r => r.Template).ToList();
        if (await StructWindow.Ask(this, "構造体の確認", "読み込むテンプレートと登録済みのテンプレートで、同じ名前の構造体の内容が違います。どちらにそろえるか選んでください。選んだ内容が、その構造体を使うすべてのテンプレートに入ります。",
            "選んだ内容で読み込む", "読み込みをやめる", StructChoice.ForImport(Vm.ImportConflicts(rows), incoming)) is not { } structs) return;
        Vm.Import(rows, TemplateExchange.ReadOrder(m.ToArray()), structs);
    });

    /// <summary>参考URLをブラウザで開く。</summary>
    private async void Link_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var text = (string)((Control)sender!).DataContext!;
        if (ReferenceLink.Parse(text) is not { } uri) await Dialogs.Message(this, "参考URL", $"開けるのは、https:// か http:// から始まるURLだけです。\n{text}");
        else if (!await Launcher.LaunchUriAsync(uri)) await Dialogs.Message(this, "参考URL", $"ブラウザで開けませんでした。\n{text}");
    });

    private static FilePickerFileType MapType => new("変換表 (CSV)") { Patterns = ["*" + DeviceMap.Extension] };

    private async void ReadMap_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "変換表を読み込む", FileTypeFilter = [MapType], SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(MainViewModel.MapFolder()) });
        if (files.Count == 0) return;
        using var m = new MemoryStream();
        await using (var s = await files[0].OpenReadAsync()) await s.CopyToAsync(m);
        var problems = Vm.ReadMap(m.ToArray(), files[0].Name, files[0].TryGetLocalPath());
        if (problems.Count > 0)
            await Dialogs.Message(this, "変換表の確認", "変換表を読み込みましたが、確認が必要な行があります。\n\n" + string.Join("\n", problems.Take(12)) + (problems.Count > 12 ? $"\nほか {problems.Count - 12}件" : ""));
    });

    private async void WriteMap_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var map = Vm.CreateMap();
        if (map.Rows.Count == 0) { await Dialogs.Message(this, "変換表", "番号の決まったラベルがありません。先に、ラベルに番号を割り付けてください。"); return; }
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = "変換表を書き出す", SuggestedFileName = Vm.MapFileName, SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(MainViewModel.MapFolder()),
            DefaultExtension = DeviceMap.Extension[1..], FileTypeChoices = [MapType], ShowOverwritePrompt = true,
        });
        if (file == null) return;
        var path = file.TryGetLocalPath();
        // 読み込んだ後に Excel で直したものを、気づかずに消さないようにする
        if (path != null && Vm.MapFile is { } last && last.Path == path && File.Exists(path) && !File.ReadAllBytes(path).SequenceEqual(last.Data)
            && !await Dialogs.Confirm(this, "変換表", $"「{file.Name}」は、このアプリで読み込んだ後に書き換えられています。このまま保存すると、その変更は消えます。\n変更を残すときは「キャンセル」を押し、先に「読み込む」で読み直してください。", "上書きする")) return;
        var data = map.ToCsv();
        try
        {
            await using var s = await file.OpenWriteAsync();
            s.SetLength(0);
            await s.WriteAsync(data);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { throw new IOException($"「{file.Name}」に保存できません。Excelで開いているときは、閉じてからもう一度保存してください。\n{x.Message}"); }
        Vm.MapSaved(map, data, file.Name, path);
    });

    private void ClearMap_Click(object? sender, RoutedEventArgs e) => Vm.ClearMap();

    private async void Print_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        await new PrintWindow(PrintSource.Of(Vm), Vm.Settings.Print).ShowDialog(this);
        Vm.Store.SaveSettings(Vm.Settings); // 用紙とプリンタを次も使う
    });

    private async void Settings_Click(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        if (await new SettingsWindow(Vm.Settings, Vm.Store).ShowDialog<AppSettings?>(this) is not { } s) return;
        var folder = s.TemplateFolder.Length > 0 ? s.TemplateFolder : Path.Combine(App.ExeFolder, TemplateLocation.FolderName);
        var changed = s.TemplateFolder != Vm.Settings.TemplateFolder && !TemplateLocation.IsSame(folder, Vm.Store.TemplateFolder);
        if (changed && !TemplateLocation.CanWrite(folder))
        {
            await Dialogs.Message(this, "保存場所を変えられません", $"このフォルダには書き込めません。別のフォルダを選んでください。\n{folder}");
            return;
        }
        (s.Collapsed, s.LastFolder, s.HidesList, s.HidesTable, s.HidesLadder, s.Print, s.KeepsLabels) =
            (Vm.Settings.Collapsed, Vm.Settings.LastFolder, Vm.Settings.HidesList, Vm.Settings.HidesTable, Vm.Settings.HidesLadder, Vm.Settings.Print, Vm.Settings.KeepsLabels);
        Vm.ApplySettings(s);
        if (!changed) return;
        var count = TemplateLocation.Count(Vm.Store.TemplateFolder);
        Vm.ChangeFolder(folder, count > 0 && await Dialogs.Confirm(this, "保存場所の変更",
            $"いまのテンプレート{count}件を、新しい場所にコピーしますか?\n{folder}\n\nどちらを選んでも、いまの場所のファイルは消えません。新しい場所に同じファイルがあるときは、上書きしません。", "コピーする", "コピーしない"));
        await UnifyStructs();
    });
}
