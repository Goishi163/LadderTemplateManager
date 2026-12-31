using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>LadderDiagram を描画する。</summary>
public class LadderView : Control
{
    public static readonly StyledProperty<LadderDiagram?> DiagramProperty =
        AvaloniaProperty.Register<LadderView, LadderDiagram?>(nameof(Diagram));

    public LadderDiagram? Diagram { get => GetValue(DiagramProperty); set => SetValue(DiagramProperty, value); }

    /// <summary>値の入っていない変数を赤で示す。編集画面では変数が普通なので使わない。</summary>
    public bool HighlightVariables { get; set; } = true;

    private const double Cw = 104, Ch = 62, Pad = 16;
    private static readonly IPen Pen = new Pen(Brushes.Black, 1.4);
    private static readonly IBrush SubBrush = new SolidColorBrush(Color.Parse("#2E7D32"));
    private static readonly IBrush MissingBrush = new SolidColorBrush(Color.Parse("#C62828"));
    private static readonly IBrush StatementBrush = new SolidColorBrush(Color.Parse("#00695C"));

    /// <summary>ラベル、構造体のメンバ、FB のインスタンス名。</summary>
    public static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#D1148C"));

    static LadderView()
    {
        AffectsMeasure<LadderView>(DiagramProperty);
        AffectsRender<LadderView>(DiagramProperty);
    }

    /// <summary>ステートメント1行の高さ。</summary>
    public const double StatementHeight = Ch / 2;

    /// <summary>その高さにある回路の番号。なければ -1。</summary>
    public int CircuitAt(double y) => Diagram?.Circuits.FindIndex(c => y >= Pad + c.Top * Ch && y < Pad + c.Bottom * Ch) ?? -1;

    /// <summary>回路のステートメントを書く場所の、左上と幅。</summary>
    public Rect StatementArea(int circuit) => new(Pad, Pad + Diagram!.Circuits[circuit].Top * Ch, Diagram.Width * Cw, StatementHeight);

    /// <summary>縮める前の図の幅。</summary>
    public double NaturalWidth => Diagram is { } d ? d.Width * Cw + Pad * 2 : 0;

    protected override Size MeasureOverride(Size availableSize) =>
        Diagram is { } d ? new(d.Width * Cw + Pad * 2, d.Height * Ch + Pad * 2) : default;

    public override void Render(DrawingContext g)
    {
        if (Diagram is not { } d) return;
        g.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // 線のない所でもクリックを受け取る
        foreach (var s in d.Shapes) Draw(g, s);
    }

    /// <summary>印刷用に、図の一部だけを描く。top と bottom は行の単位。左上が (0, 0) になる。</summary>
    public void DrawPart(DrawingContext g, double top, double bottom)
    {
        using var clip = g.PushClip(new Rect(0, 0, PartWidth, PartHeight(bottom - top)));
        using var move = g.PushTransform(Matrix.CreateTranslation(PartEdge - Pad, PartEdge - Pad - top * Ch));
        foreach (var s in Diagram!.Shapes.Where(s => s.Y2 >= top && s.Y < bottom)) Draw(g, s);
    }

    private const double PartEdge = 2; // 端の線の太さの分
    public double PartWidth => Diagram!.Width * Cw + PartEdge * 2;
    public static double PartHeight(double rows) => rows * Ch + PartEdge * 2;
    /// <summary>その高さに入る行数。</summary>
    public static double RowsIn(double height) => Math.Max(0, (height - PartEdge * 2) / Ch);

    private void Draw(DrawingContext g, Shape s)
    {
        double x = Pad + s.X * Cw, y = Pad + s.Y * Ch, x2 = Pad + s.X2 * Cw, y2 = Pad + s.Y2 * Ch;
        double mid = y + Ch / 2, cx = (x + x2) / 2;
        void L(double ax, double ay, double bx, double by) => g.DrawLine(Pen, new(ax, ay), new(bx, by));

        switch (s.Kind)
        {
            case ShapeKind.Line:
                L(x, y, x2, y2);
                break;
            case ShapeKind.Statement:
                Text(g, s.Text, x + 4, y + 6, maxWidth: x2 - x, StatementBrush, center: false);
                break;
            case ShapeKind.Error:
                Text(g, s.Text, x + 4, y + 20, maxWidth: x2 - x, MissingBrush, center: false);
                break;
            case ShapeKind.FbBox:
                g.DrawRectangle(null, Pen, new Rect(x, y, x2 - x, y2 - y));
                Text(g, s.Text, cx, y + 3, x2 - x - 8, Brushes.Black, center: true);
                Text(g, s.SubText, cx, y + 20, x2 - x - 8, HighlightVariables && s.SubText.Contains('{') ? MissingBrush : Diagram!.IsLabel(s.SubText) ? LabelBrush : Brushes.Black, center: true);
                break;
            case ShapeKind.FbInput:
                L(x - 10, (y + y2) / 2, x, (y + y2) / 2);
                Text(g, s.Text, x + 6, y + 2, (x2 - x) / 2 - 8, Brushes.Black, center: false);
                break;
            case ShapeKind.FbOutput:
                L(x2, (y + y2) / 2, x2 + 10, (y + y2) / 2);
                Text(g, s.Text, x2 - 6 - Math.Min((x2 - x) / 2 - 8, s.Text.Length * 9), y + 2, (x2 - x) / 2 - 8, Brushes.Black, center: false);
                break;
            case ShapeKind.Coil:
                L(x, mid, cx - 14, mid);
                L(cx + 14, mid, x2, mid);
                Arc(g, cx - 8, mid, left: true);
                Arc(g, cx + 8, mid, left: false);
                Label(g, s, cx, y, x2 - x);
                break;
            case ShapeKind.Compare or ShapeKind.Box or ShapeKind.Inline:
                const double m = 8;
                L(x, mid, x + m, mid);
                L(x2 - m, mid, x2, mid);
                g.DrawRectangle(null, Pen, new Rect(x + m, mid - 11, x2 - x - m * 2, 22));
                Text(g, s.Text, cx, mid - 8, x2 - x - m * 2 - 6, TextBrush(s.Text), center: true, labels: LabelsIn(s));
                Text(g, s.SubText, cx, mid + 13, x2 - x, SubBrush, center: true, size: 10.5);
                break;
            default:
                L(x, mid, cx - 7, mid);
                L(cx + 7, mid, x2, mid);
                L(cx - 7, mid - 10, cx - 7, mid + 10);
                L(cx + 7, mid - 10, cx + 7, mid + 10);
                if (s.Kind == ShapeKind.NormallyClosed) L(cx - 10, mid + 10, cx + 10, mid - 10);
                if (s.Kind is ShapeKind.Rising or ShapeKind.Falling)
                {
                    L(cx, mid - 8, cx, mid + 8);
                    var (tip, back) = s.Kind == ShapeKind.Rising ? (mid - 8, mid - 3) : (mid + 8, mid + 3);
                    L(cx, tip, cx - 4, back);
                    L(cx, tip, cx + 4, back);
                }
                Label(g, s, cx, y, x2 - x);
                break;
        }
    }

    private void Label(DrawingContext g, Shape s, double cx, double y, double width)
    {
        Text(g, s.Text, cx, y + 2, width - 4, TextBrush(s.Text), center: true, labels: LabelsIn(s));
        Text(g, s.SubText, cx, y + Ch / 2 + 13, width - 4, SubBrush, center: true, size: 10.5);
    }

    /// <summary>ラベルの色にする場所。値の入っていない変数があるときは、全体を赤にするので色を付けない。</summary>
    private IEnumerable<(int Start, int Length)> LabelsIn(Shape s) => HighlightVariables && s.Text.Contains('{') ? [] : Diagram!.FindLabels(s);

    private IBrush TextBrush(string text) => HighlightVariables && text.Contains('{') ? MissingBrush : Brushes.Black;

    private static void Arc(DrawingContext g, double x, double mid, bool left)
    {
        var geometry = new StreamGeometry();
        using (var c = geometry.Open())
        {
            c.BeginFigure(new(x, mid - 11), false);
            c.ArcTo(new(x, mid + 11), new(13, 13), 0, false, left ? SweepDirection.CounterClockwise : SweepDirection.Clockwise);
            c.EndFigure(false);
        }
        g.DrawGeometry(null, Pen, geometry);
    }

    public static FontFamily TextFamily => Application.Current?.FindResource("ContentControlThemeFontFamily") as FontFamily ?? FontFamily.Default;

    private static void Text(DrawingContext g, string text, double x, double y, double maxWidth, IBrush brush, bool center, double size = 13,
        IEnumerable<(int Start, int Length)>? labels = null)
    {
        if (text.Length == 0) return;
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(TextFamily), size, brush)
        { MaxTextWidth = Math.Max(1, maxWidth), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        foreach (var (start, length) in labels ?? []) t.SetForegroundBrush(LabelBrush, start, length);
        PrintPage.DrawText(g, t, new(center ? x - t.Width / 2 : x, y), text, brush, labels);
    }
}
