using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace LadderTemplates.App;

/// <summary>
/// 左の一覧をドラッグで並べ替える。動かせるのは、同じ分類の中の、分類どうしかテンプレートどうしだけ。
/// 別の分類へは落とせない (手が滑って分類が変わるのを防ぐため)。
/// </summary>
internal sealed class TreeDrag
{
    /// <summary>これより動かしたら、クリックではなくドラッグとみなす。</summary>
    private const double Threshold = 6;
    private readonly TreeView _tree;
    private readonly Control _line;
    private readonly Func<ITreeNode, IReadOnlyList<ITreeNode>> _siblings;
    private readonly Action<ITreeNode, int?> _drop;
    private ITreeNode? _node;
    private Point _start;
    private bool _dragging;
    private int? _index;

    /// <param name="line">落とす場所を示す線。一覧と同じ場所に重ねておく</param>
    /// <param name="siblings">並べ替えられる相手。並べ替えられなければ空</param>
    /// <param name="drop">落とした。場所は相手の中での番号で、落とせない場所なら null</param>
    public TreeDrag(TreeView tree, Control line, Func<ITreeNode, IReadOnlyList<ITreeNode>> siblings, Action<ITreeNode, int?> drop)
    {
        (_tree, _line, _siblings, _drop) = (tree, line, siblings, drop);
        tree.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
        tree.AddHandler(InputElement.PointerMovedEvent, Moved, RoutingStrategies.Tunnel | RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        tree.AddHandler(InputElement.PointerReleasedEvent, Released, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        tree.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => { if (_dragging) End(); }, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        End();
        if (!e.GetCurrentPoint(_tree).Properties.IsLeftButtonPressed || e.Source is not Visual v
            || v.FindAncestorOfType<ToggleButton>(true) != null || v.FindAncestorOfType<ScrollBar>(true) != null) return;
        _node = v.FindAncestorOfType<TreeViewItem>(true)?.DataContext as ITreeNode;
        _start = e.GetPosition(_tree);
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (_node == null) return;
        if (!e.GetCurrentPoint(_tree).Properties.IsLeftButtonPressed) { End(); return; }
        var p = e.GetPosition(_tree);
        if (!_dragging)
        {
            if (Math.Abs(p.Y - _start.Y) < Threshold) return;
            if (_siblings(_node).Count == 0) { _node = null; return; }
            _dragging = true;
            _tree.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
            e.Pointer.Capture(_tree);
        }
        // 端まで動かしたら、続きが見えるように送る
        if (_tree.FindDescendantOfType<ScrollViewer>() is { } scroll && (p.Y < 24 ? -16 : p.Y > _tree.Bounds.Height - 24 ? 16 : 0) is var step and not 0)
            scroll.Offset = scroll.Offset.WithY(Math.Clamp(scroll.Offset.Y + step, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        ShowLine(p.Y);
        e.Handled = true;
    }

    private void ShowLine(double y)
    {
        var rows = _siblings(_node!).Select(n => _tree.TreeContainerFromItem(n)).OfType<Control>()
            .Select(c => (Top: c.TranslatePoint(default, _tree)?.Y ?? 0, c.Bounds.Height)).ToList();
        _index = null;
        _line.IsVisible = false;
        if (rows.Count != _siblings(_node!).Count || y < rows[0].Top - 16 || y > rows[^1].Top + rows[^1].Height + 16) return;
        var i = rows.Count(r => y > r.Top + r.Height / 2);
        _index = i;
        _line.Margin = new(8, Math.Clamp((i < rows.Count ? rows[i].Top : rows[^1].Top + rows[^1].Height) - 1, 0, Math.Max(0, _tree.Bounds.Height - 2)), 8, 0);
        _line.IsVisible = true;
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging) { _node = null; return; }
        var (node, index) = (_node!, _index);
        e.Handled = true;
        End();
        e.Pointer.Capture(null);
        if (index is { } i && _siblings(node).ToList().IndexOf(node) is var from && i > from) index = i - 1; // 自分が抜けた分
        _drop(node, index);
    }

    private void End()
    {
        (_node, _dragging, _index) = (null, false, null);
        _line.IsVisible = false;
        _tree.Cursor = Cursor.Default;
    }
}
