using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace LadderTemplates.App;

/// <summary>
/// 番号を入れるタブを開いているとき、右にラダーを並べる。ほかのタブでは、表を画面いっぱいに使う。
/// 画面の幅が足りないときは並べず、ラダーを1つのタブにする。
/// </summary>
internal sealed class SideBySide
{
    private const double MinWidth = 880;
    private readonly Grid _panes;
    private readonly Control _leftPane, _splitter, _side, _ladder;
    private readonly Decorator _sideHost, _tabHost;
    private readonly TabControl _tabs;
    private readonly TabItem _ladderTab;
    private readonly TabItem[] _inputTabs;
    private GridLength _left, _right;
    private enum View { Both, Left, Ladder }
    private View _view = View.Both;
    private bool _hidesLeft, _hidesLadder;

    /// <summary>左右に並べられる幅があるか。タブを切り替えても変わらない。</summary>
    public bool IsWide { get; private set; } = true;
    public event Action? WideChanged;
    /// <summary>左を隠して、ラダーだけを大きく出す。並べられない幅のときは使わない。</summary>
    public bool HidesLeft { get => _hidesLeft; set { _hidesLeft = value; Update(); } }
    /// <summary>ラダーを隠して、左を画面いっぱいに出す。並べられない幅のときは、ラダーのタブがあるので使わない。</summary>
    public bool HidesLadder { get => _hidesLadder; set { _hidesLadder = value; Update(); } }

    /// <param name="panes">3列の Grid。左がタブ、真ん中が仕切り、右がラダー</param>
    /// <param name="ladder">ラダーの中身。右の枠とタブの間で移す</param>
    public SideBySide(Grid panes, Control left, Control splitter, Control side, Decorator sideHost, Decorator tabHost, Control ladder, TabControl tabs, TabItem ladderTab, params TabItem[] inputTabs)
    {
        (_panes, _leftPane, _splitter, _side, _sideHost, _tabHost, _ladder, _tabs, _ladderTab, _inputTabs) = (panes, left, splitter, side, sideHost, tabHost, ladder, tabs, ladderTab, inputTabs);
        (_left, _right) = (panes.ColumnDefinitions[0].Width, panes.ColumnDefinitions[2].Width);
        _ladderTab.IsVisible = false;
        panes.SizeChanged += (_, _) => Update();
        tabs.SelectionChanged += (_, e) => { if (e.Source == tabs) Update(); };
    }

    private void Update()
    {
        if (_panes.Bounds.Width <= 0) return; // まだ画面に出ていない
        var wide = _panes.Bounds.Width >= MinWidth;
        if (wide != IsWide)
        {
            IsWide = wide;
            _sideHost.Child = _tabHost.Child = null;
            (wide ? _sideHost : _tabHost).Child = _ladder;
            _ladderTab.IsVisible = !wide;
            if (wide && _tabs.SelectedItem == _ladderTab) _tabs.SelectedIndex = 0;
            WideChanged?.Invoke();
        }
        var view = !wide ? View.Left : HidesLeft ? View.Ladder : !HidesLadder && _inputTabs.Contains(_tabs.SelectedItem) ? View.Both : View.Left;
        if (view == _view) return;
        var c = _panes.ColumnDefinitions;
        if (_view == View.Both) (_left, _right) = (c[0].Width, c[2].Width); // 仕切りを動かした幅を覚えておく
        _view = view;
        (_leftPane.IsVisible, _splitter.IsVisible, _side.IsVisible) = (view != View.Ladder, view == View.Both, view != View.Left);
        (c[0].MinWidth, c[2].MinWidth) = view == View.Both ? (360, 360) : (0, 0);
        var none = new GridLength(0);
        (c[0].Width, c[1].Width, c[2].Width) = view switch
        {
            View.Both => (_left, new GridLength(10), _right),
            View.Left => (GridLength.Star, none, none),
            _ => (none, none, GridLength.Star),
        };
    }

    /// <summary>ラダーを、枠の幅に収まるように縮める。文字が読めなくなるほどには縮めず、横にスクロールする。</summary>
    public static void Fit(ScrollViewer scroll, LayoutTransformControl zoom, LadderView ladder)
    {
        void Update()
        {
            if (scroll.Viewport.Width <= 0 || ladder.NaturalWidth <= 0) return;
            var scale = Math.Clamp((scroll.Viewport.Width - 1) / ladder.NaturalWidth, 0.7, 1);
            if (zoom.LayoutTransform is not ScaleTransform t || Math.Abs(t.ScaleX - scale) > 0.001) zoom.LayoutTransform = new ScaleTransform(scale, scale);
        }
        scroll.PropertyChanged += (_, e) => { if (e.Property == ScrollViewer.ViewportProperty) Update(); };
        ladder.PropertyChanged += (_, e) => { if (e.Property == LadderView.DiagramProperty) Update(); };
    }

    /// <summary>画面からはみ出さない大きさにする。</summary>
    public static void FitToScreen(Window window)
    {
        if ((window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary) is not { } screen) return;
        double w = screen.WorkingArea.Width / screen.Scaling, h = screen.WorkingArea.Height / screen.Scaling - 32; // 32 はタイトルバー
        (window.Width, window.Height) = (Math.Max(window.MinWidth, Math.Min(window.Width, w)), Math.Max(window.MinHeight, Math.Min(window.Height, h)));
    }
}
