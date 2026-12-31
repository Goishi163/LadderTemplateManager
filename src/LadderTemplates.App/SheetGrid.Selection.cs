using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace LadderTemplates.App;

/// <summary>
/// Excel と同じように、セルの範囲を選んで操作する部分。
/// DataGrid は行ごとにしか選べないので、範囲は番号で覚えておき、見えているセルに印 (range) を付けて色を変える。
/// </summary>
public partial class SheetGrid
{
    // 選び始めたセルと、いまの端のセル。列は _columns の番号
    private (int Row, int Column)? _anchor;
    private (int Row, int Column) _end;
    private bool _selecting;

    private (int Top, int Left, int Bottom, int Right)? Range()
    {
        var last = All().Count - 1;
        if (_anchor is not { } a || last < 0) return null;
        return (Math.Min(Math.Min(a.Row, _end.Row), last), Math.Min(a.Column, _end.Column), Math.Min(Math.Max(a.Row, _end.Row), last), Math.Max(a.Column, _end.Column));
    }

    private void Rows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset) ClearSelection();
    }

    private void ClearSelection()
    {
        _anchor = null;
        Highlight();
    }

    /// <summary>表の書き換えを知らせる。行が作り直されても、同じ場所を選んだままにする。</summary>
    private void NotifyEdited()
    {
        var (anchor, end) = (_anchor, _end);
        Edited?.Invoke();
        if (anchor is { } a) Select(a, end);
    }

    private DataGridColumn? ColumnOf(int i) => Table.Columns.FirstOrDefault(c => Equals(c.Tag, _columns[i].Path));

    private void Select((int Row, int Column) anchor, (int Row, int Column) end)
    {
        var rows = All();
        if (rows.Count == 0 || _columns.Count == 0) { ClearSelection(); return; }
        (int, int) Clamp((int Row, int Column) c) => (Math.Clamp(c.Row, 0, rows.Count - 1), Math.Clamp(c.Column, 0, _columns.Count - 1));
        _anchor = Clamp(anchor);
        _end = Clamp(end);
        // 書き換えは、選び始めたセルで始める
        if (Table.SelectedItem != rows[_anchor.Value.Row]) Table.SelectedItem = rows[_anchor.Value.Row];
        if (ColumnOf(_anchor.Value.Column) is { } column && Table.CurrentColumn != column) Table.CurrentColumn = column;
        Table.ScrollIntoView(rows[_end.Row], ColumnOf(_end.Column));
        Highlight();
    }

    /// <summary>見えているセルに、選んだ範囲の印を付ける。</summary>
    private void Highlight()
    {
        var rows = All();
        var range = Range();
        foreach (var row in Table.GetVisualDescendants().OfType<DataGridRow>())
        {
            var r = row.DataContext is ISheetRow item ? rows.IndexOf(item) : -1;
            for (var c = 0; c < _columns.Count; c++)
                if (ColumnOf(c)?.GetCellContent(row)?.FindAncestorOfType<DataGridCell>() is { } cell)
                    cell.Classes.Set("range", range is { } g && r >= g.Top && r <= g.Bottom && c >= g.Left && c <= g.Right);
        }
    }

    private (int Row, int Column)? CellAt(Visual? source)
    {
        if (source?.FindAncestorOfType<DataGridCell>(includeSelf: true) is not { } cell || cell.FindAncestorOfType<DataGridRow>() is not { DataContext: ISheetRow item } row) return null;
        for (var c = 0; c < _columns.Count; c++)
            if (ColumnOf(c)?.GetCellContent(row)?.FindAncestorOfType<DataGridCell>() == cell) return (All().IndexOf(item), c);
        return null;
    }

    private void Move(int rows, int columns, bool extend)
    {
        if (_anchor is not { } a) { Select((0, 0), (0, 0)); return; }
        var from = extend ? _end : a;
        var to = (from.Row + rows, from.Column + columns);
        Select(extend ? a : to, to);
    }

    /// <summary>選んだ範囲のうち、書き換えられるセルをまとめて変える。</summary>
    private void Fill(Func<(ISheetRow Row, string Path), string> value, string done)
    {
        if (Range() is not { } g) return;
        var rows = All();
        var count = 0;
        for (var r = g.Top; r <= g.Bottom; r++)
            foreach (var c in _columns.Skip(g.Left).Take(g.Right - g.Left + 1).Where(c => !c.ReadOnly && rows[r].CanEdit(c.Path)))
            {
                rows[r].Set(c.Path, value((rows[r], c.Path)));
                count++;
            }
        Info.Text = count == 0 ? "書き換えられるセルがありません。" : $"{count}個のセル{done}";
        if (count > 0) NotifyEdited();
    }

    private void CopyRange()
    {
        if (Range() is not { } g) return;
        var columns = _columns.Skip(g.Left).Take(g.Right - g.Left + 1).ToList();
        Copy(Selected(), columns);
    }

    private void ClearRange() => Fill(_ => "", "を空にしました。");

    /// <summary>範囲の一番上の行を、下の行へ写す (Ctrl+D)。</summary>
    private void FillDown()
    {
        if (Range() is not { } g || g.Bottom == g.Top) return;
        var top = _columns.ToDictionary(c => c.Path, c => All()[g.Top].Get(c.Path));
        Fill(c => top[c.Path], "に、上の行と同じ内容を入れました。");
    }

    private void CopyRange_Click(object? sender, RoutedEventArgs e) => CopyRange();
    private void ClearRange_Click(object? sender, RoutedEventArgs e) => ClearRange();
    private void FillDown_Click(object? sender, RoutedEventArgs e) => FillDown();

    private void SetUpSelection()
    {
        Table.LoadingRow += (_, _) => Dispatcher.UIThread.Post(Highlight, DispatcherPriority.Loaded);
        Table.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Handled || (e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) != null || CellAt(e.Source as Visual) is not { } cell) return;
            var button = e.GetCurrentPoint(Table).Properties;
            if (button.IsRightButtonPressed)
            {
                if (Range() is not { } g || cell.Row < g.Top || cell.Row > g.Bottom || cell.Column < g.Left || cell.Column > g.Right) Select(cell, cell);
                return;
            }
            if (!button.IsLeftButtonPressed) return;
            e.Handled = true;
            Table.CommitEdit();
            Table.Focus();
            if (e.ClickCount == 2) { Select(cell, cell); Table.BeginEdit(); return; }
            Select(e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _anchor is { } a ? a : cell, cell);
            _selecting = true;
            e.Pointer.Capture(Table);
        }, RoutingStrategies.Tunnel);
        Table.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_selecting && _anchor is { } a && CellAt(Table.InputHitTest(e.GetPosition(Table)) as Visual) is { } cell && cell != _end) Select(a, cell);
        }, RoutingStrategies.Tunnel);
        Table.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!_selecting) return;
            _selecting = false;
            e.Pointer.Capture(null);
        }, RoutingStrategies.Tunnel);
        Table.PointerCaptureLost += (_, _) => _selecting = false;
        Table.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var shift = e.KeyModifiers == KeyModifiers.Shift;
        if (e.Handled || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift or KeyModifiers.Control)) return;
        if (e.Source is TextBox box)
        {
            // セルを書いている途中でも、複数のセルをコピーしてあれば表として貼り付ける
            if (e is { KeyModifiers: KeyModifiers.Control, Key: Key.V }) { e.Handled = true; PasteInto(box); }
            else if (e.KeyModifiers != KeyModifiers.Control && e.Key is Key.Enter or Key.Tab)
            {
                e.Handled = true;
                Table.CommitEdit();
                Table.Focus();
                Move(e.Key == Key.Enter ? shift ? -1 : 1 : 0, e.Key == Key.Tab ? shift ? -1 : 1 : 0, extend: false);
            }
            return;
        }
        Action? action = e.KeyModifiers == KeyModifiers.Control
            ? e.Key switch
            {
                Key.C => CopyRange,
                Key.X => () => { CopyRange(); ClearRange(); },
                Key.V => Paste,
                Key.D => FillDown,
                Key.A => () => Select((0, 0), (All().Count - 1, _columns.Count - 1)),
                _ => null,
            }
            : e.Key switch
            {
                Key.Up => () => Move(-1, 0, shift),
                Key.Down => () => Move(1, 0, shift),
                Key.Left => () => Move(0, -1, shift),
                Key.Right => () => Move(0, 1, shift),
                Key.Enter => () => Move(shift ? -1 : 1, 0, false),
                Key.Tab => () => Move(0, shift ? -1 : 1, false),
                Key.Delete or Key.Back => ClearRange,
                Key.F2 => () => Table.BeginEdit(),
                _ => null,
            };
        if (action == null) return;
        e.Handled = true;
        action();
    }
}
