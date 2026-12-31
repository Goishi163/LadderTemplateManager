using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>SheetGrid に出す行。</summary>
public interface ISheetRow
{
    /// <summary>種類の見出し。</summary>
    string Group { get; }
    /// <summary>貼り付けるときに行を探す文字。先頭は書き方、続けてデバイス名。</summary>
    string[] Keys { get; }
    string Get(string column);
    void Set(string column, string text);
    bool CanEdit(string column) => true;
}

/// <summary>Excel との間で、セルの範囲をコピー・貼り付けできる表。種類ごとに見出しを付ける。</summary>
public partial class SheetGrid : UserControl // セルの選び方は SheetGrid.Selection.cs
{
    private sealed record Column(string Header, string Path, string Width, bool ReadOnly, bool Copy);

    public static readonly StyledProperty<IEnumerable?> RowsProperty = AvaloniaProperty.Register<SheetGrid, IEnumerable?>(nameof(Rows));
    public static readonly StyledProperty<PlcSeries> SeriesProperty = AvaloniaProperty.Register<SheetGrid, PlcSeries>(nameof(Series));

    public IEnumerable? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public PlcSeries Series { get => GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    /// <summary>種類ごとの見出しを付ける。</summary>
    public bool Grouped { get; set; } = true;
    /// <summary>幅の狭い場所に置くとき。ボタンの文字を短くする。</summary>
    public bool Compact { set { if (value) (PasteButton.Content, CopyButton.Content, Info.Text) = ("貼り付け", "コピー", "Excelの「変数、値」を貼り付けられます"); } }
    /// <summary>行を足したり消したりできる表にする。</summary>
    public bool CanChangeRows { set => AddButton.IsVisible = DeleteButton.IsVisible = value; }
    public bool ShowButtons { set => PasteButton.IsVisible = CopyButton.IsVisible = Info.IsVisible = Caption.IsVisible = value; }
    /// <summary>行を並べ替えられる表にする。左端の印をドラッグするか、ボタンか Alt+↑↓ で、同じ種類の中を動かす。</summary>
    public bool CanMoveRows
    {
        set
        {
            _canMove = UpButton.IsVisible = DownButton.IsVisible = value;
            if (value) Info.Text = "Excelと同じように入力、貼り付けできます。左端の≡をドラッグすると並べ替え";
        }
    }
    private bool _canMove;
    private ISheetRow? _dragging;
    private DataGridRow? _dropRow;
    /// <summary>並べ替えた後の、すべての行の順番。</summary>
    public event Action<List<ISheetRow>>? Reordered;
    public string Guide { set => Info.Text = value; }
    public string PasteLabel { set => PasteButton.Content = value; }
    public event Action? AddRow;
    public event Action<List<ISheetRow>>? DeleteRows;
    /// <summary>貼り付けを、セルへ入れる前に受け取る。扱ったら結果の文を返し、セルへ入れるときは null を返す。</summary>
    public Func<string, string?>? PasteText { get; set; }
    public string Title { set => Caption.Text = value; }

    private List<Column> _columns = [];
    /// <summary>セルの入力や貼り付けが終わった。</summary>
    public event Action? Edited;

    /// <summary>列の指定。「見出し,プロパティ,幅,印」を | で区切る。印は r: 書き換え不可、x: コピーに含めない。</summary>
    public string Columns
    {
        set
        {
            _columns = value.Split('|').Select(c => c.Split(',')).Select(p => new Column(p[0], p[1], p[2], p[3].Contains('r'), !p[3].Contains('x'))).ToList();
            Table.Columns.Clear();
            if (_canMove)
                Table.Columns.Add(new DataGridTemplateColumn
                {
                    Width = new(26), IsReadOnly = true, CanUserResize = false, Tag = HandleTag,
                    CellTemplate = new FuncDataTemplate<object>((_, _) => new Border
                    {
                        Tag = HandleTag, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
                        Child = new TextBlock { Text = "≡", Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    }),
                });
            foreach (var c in _columns)
            {
                DataGridColumn column = c.Path == "Status"
                    ? new DataGridTemplateColumn { CellTemplate = new FuncDataTemplate<object>((_, _) => new TextBlock
                    {
                        [!TextBlock.TextProperty] = new Binding("Status"), [!TextBlock.ForegroundProperty] = new Binding("StatusBrush"),
                        [!ToolTip.TipProperty] = new Binding("Status"), FontSize = 12, Margin = new(8, 0),
                        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    }) }
                    : new DataGridTextColumn { Binding = new Binding(c.Path) };
                (column.Header, column.IsReadOnly, column.Tag) = (c.Header, c.ReadOnly, c.Path);
                column.Width = c.Width.EndsWith('*') ? new(c.Width.Length > 1 ? double.Parse(c.Width[..^1]) : 1, DataGridLengthUnitType.Star) : new(double.Parse(c.Width));
                Table.Columns.Add(column);
            }
        }
    }

    private const string HandleTag = "handle";
    private static readonly IBrush DropBrush = new SolidColorBrush(Color.Parse("#FFE3B3"));

    private void Up_Click(object? sender, RoutedEventArgs e) => Step(up: true);
    private void Down_Click(object? sender, RoutedEventArgs e) => Step(up: false);
    private void Step(bool up)
    {
        Table.CommitEdit();
        Reorder(RowOrder.Step(All(), Selected(), up, r => r.Group), Selected());
    }

    private void Reorder(List<ISheetRow>? order, List<ISheetRow> selected)
    {
        if (order == null || selected.Count == 0) return;
        var (left, right) = Range() is { } g ? (g.Left, g.Right) : (0, _columns.Count - 1);
        Reordered?.Invoke(order);
        Select((order.IndexOf(selected[0]), left), (order.IndexOf(selected[^1]), right));
    }

    private void SetUpDrag()
    {
        // 押した所の行。種類の見出しの上なら null
        DataGridRow? RowAt(PointerEventArgs e) => (Table.InputHitTest(e.GetPosition(Table)) as Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true);
        void Mark(DataGridRow? row)
        {
            if (_dropRow == row) return;
            _dropRow?.ClearValue(BackgroundProperty);
            _dropRow = row;
            if (row != null) row.Background = DropBrush;
        }
        Table.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!_canMove || !e.GetCurrentPoint(Table).Properties.IsLeftButtonPressed) return;
            var handle = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => Equals(b.Tag, HandleTag));
            if (handle?.DataContext is not ISheetRow row) return;
            Table.CommitEdit();
            _dragging = row;
            // 選んである複数の行の1つをつかんだら、まとめて動かす
            if (!Selected().Contains(row) && All().IndexOf(row) is var i) Select((i, 0), (i, _columns.Count - 1));
            e.Pointer.Capture(Table);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Table.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_dragging == null) return;
            Mark(RowAt(e) is { DataContext: ISheetRow r } row && r != _dragging && r.Group == _dragging.Group ? row : null);
        }, RoutingStrategies.Tunnel);
        Table.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (_dragging is not { } row) return;
            var target = RowAt(e)?.DataContext as ISheetRow;
            _dragging = null;
            Mark(null);
            e.Pointer.Capture(null);
            e.Handled = true;
            var selected = Selected().Where(r => r.Group == row.Group).ToList();
            if (target != null && target != row && target.Group == row.Group) Reorder(RowOrder.MoveTo(All(), selected, target, r => r.Group), selected);
        }, RoutingStrategies.Tunnel);
        Table.PointerCaptureLost += (_, _) => { _dragging = null; Mark(null); };
        Table.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!_canMove || e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down)) return;
            e.Handled = true;
            Step(e.Key == Key.Up);
        }, RoutingStrategies.Tunnel);
    }

    public SheetGrid()
    {
        InitializeComponent();
        SetUpDrag();
        // 画面に出る前に行を渡すと種類の見出しが出ないので、出たときにもう一度渡す
        Loaded += (_, _) => ShowRows();
        Table.BeginningEdit += (_, e) => e.Cancel = e.Row.DataContext is ISheetRow r && !r.CanEdit((string)e.Column.Tag!) || Equals(e.Column.Tag, HandleTag);
        // Excel と同じく、選んだセルに打った文字で元の文字を置き換える
        Table.PreparingCellForEdit += (_, e) =>
        {
            if (e.EditingElement is TextBox box) Avalonia.Threading.Dispatcher.UIThread.Post(box.SelectAll);
        };
        // この場で行を入れ替えると、書き換えの後始末が終わっていない表が崩れるので、終わってから知らせる
        Table.CellEditEnded += (_, e) =>
        {
            if (e.EditAction == DataGridEditAction.Commit)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { Table.CommitEdit(); NotifyEdited(); });
        };
        SetUpSelection();
        // Excel と同じく、セルを選んで文字を打つと書き換えが始まる
        Table.AddHandler(TextInputEvent, (_, e) =>
        {
            if (e.Source is TextBox || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || Table.SelectedItem == null) return;
            if (!Table.BeginEdit()) return;
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox box)
            {
                box.SelectAll();
                box.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Source = box, Text = e.Text });
                // 表の側の準備が後から終わって、カーソルが先頭に戻ることがある。次の文字を打つ直前に末尾へ直す
                void ToEnd(object? _, KeyEventArgs __)
                {
                    box.RemoveHandler(KeyDownEvent, ToEnd);
                    box.ClearSelection();
                    box.CaretIndex = box.Text?.Length ?? 0;
                }
                box.AddHandler(KeyDownEvent, ToEnd, RoutingStrategies.Tunnel);
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != RowsProperty) return;
        // 別のテンプレートの行に入れ替わったら、選んだ範囲を忘れる
        if (change.OldValue is INotifyCollectionChanged old) old.CollectionChanged -= Rows_CollectionChanged;
        if (change.NewValue is INotifyCollectionChanged now) now.CollectionChanged += Rows_CollectionChanged;
        ClearSelection();
        ShowRows();
    }

    private void ShowRows()
    {
        var view = new DataGridCollectionView(Rows ?? Array.Empty<ISheetRow>());
        if (Grouped) view.GroupDescriptions.Add(new DataGridPathGroupDescription(nameof(ISheetRow.Group)));
        Table.ItemsSource = view;
    }

    private List<ISheetRow> All() => (Rows ?? Array.Empty<ISheetRow>()).Cast<ISheetRow>().ToList();
    /// <summary>選んだ範囲にある行。</summary>
    private List<ISheetRow> Selected() => Range() is { } g ? All().Skip(g.Top).Take(g.Bottom - g.Top + 1).ToList() : [];

    private void CopyAll_Click(object? sender, RoutedEventArgs e) => Copy(All(), _columns.Where(c => c.Copy).ToList(), "行");
    private void Paste_Click(object? sender, RoutedEventArgs e) => Paste();
    private void AddRow_Click(object? sender, RoutedEventArgs e) { Table.CommitEdit(); AddRow?.Invoke(); }
    private void DeleteRows_Click(object? sender, RoutedEventArgs e) { Table.CancelEdit(); DeleteRows?.Invoke(Selected()); }

    private async void Copy(List<ISheetRow> rows, List<Column> columns, string unit = "")
    {
        if (rows.Count == 0 || columns.Count == 0) return;
        try
        {
            Table.CommitEdit();
            var text = CommentTable.ToExcel(rows.Select(r => columns.Select(c => r.Get(c.Path))));
            await TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(text);
            Info.Text = (unit.Length > 0 ? $"{rows.Count}行を" : $"{rows.Count}行×{columns.Count}列を") + "コピーしました。Excelに貼り付けられます。";
        }
        catch (Exception ex) { Info.Text = "コピーできませんでした: " + ex.Message; }
    }

    private async void PasteInto(TextBox box)
    {
        var text = "";
        try { text = await TopLevel.GetTopLevel(this)!.Clipboard!.TryGetTextAsync() ?? ""; }
        catch (Exception ex) { Info.Text = "貼り付けできませんでした: " + ex.Message; }
        if (text.TrimEnd('\r', '\n').IndexOfAny(['\t', '\n']) < 0) { box.Paste(); return; }
        Table.CancelEdit();
        Paste();
    }

    private async void Paste()
    {
        try
        {
            Table.CommitEdit();
            var rows = All();
            var text = await TopLevel.GetTopLevel(this)!.Clipboard!.TryGetTextAsync() ?? "";
            if (text.Length == 0) { Info.Text = "貼り付ける文字がありません。Excelでセルをコピーしてください。"; return; }
            if (PasteText?.Invoke(text) is { } message) { Info.Text = message; return; }
            var columns = _columns.Where(c => c.Copy).ToList();
            var range = Range() ?? (0, 0, 0, 0);
            var column = Math.Max(0, columns.FindIndex(c => c == _columns[range.Left]));
            // 1つのセルを広い範囲に貼り付けたら、Excel と同じく全部のセルに入れる
            if ((range.Bottom > range.Top || range.Right > range.Left) && text.TrimEnd('\r', '\n').IndexOfAny(['\t', '\n']) < 0)
            {
                Fill(_ => CommentTable.Clean(text), "に貼り付けました。");
                return;
            }
            var (cells, skipped) = SheetPaste.Plan(rows.Select(r => r.Keys).ToList(), columns.Select(c => c.Header).ToList(),
                columns.Select(c => c.ReadOnly).ToList(), range.Top, column, text, Series);
            foreach (var (r, c, value) in cells)
                if (rows[r].CanEdit(columns[c].Path)) rows[r].Set(columns[c].Path, value);
            if (cells.Count > 0)
            {
                int Col(int c) => _columns.IndexOf(columns[c]);
                _anchor = (cells.Min(c => c.Row), Col(cells.Min(c => c.Column)));
                _end = (cells.Max(c => c.Row), Col(cells.Max(c => c.Column)));
            }
            Info.Text = cells.Count == 0 ? "貼り付けられる行がありませんでした。"
                : $"{cells.Select(c => c.Row).Distinct().Count()}行に貼り付けました。" + (skipped > 0 ? $"入る場所がなかった行: {skipped}" : "");
            NotifyEdited();
        }
        catch (Exception ex) { Info.Text = "貼り付けできませんでした: " + ex.Message; }
    }
}
