using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>印刷する表。行は、種類や構造体ごとに Group の見出しを付けて出す。</summary>
public sealed record PrintTable(string Title, string Note, string[] Columns, double[] Widths, List<(string Group, string[] Cells)> Rows)
{
    /// <summary>何も入っていない列は出さない。1列目と2列目は、手で書き込めるように空でも残す。</summary>
    public PrintTable WithoutEmptyColumns()
    {
        var keep = Enumerable.Range(0, Columns.Length).Where(i => i < 2 || Rows.Any(r => r.Cells[i].Length > 0)).ToList();
        T[] Pick<T>(T[] a) => [.. keep.Select(i => a[i])];
        return this with { Columns = Pick(Columns), Widths = Pick(Widths), Rows = [.. Rows.Select(r => (r.Group, Pick(r.Cells)))] };
    }
}

/// <summary>印刷する内容。使う画面で入れた番号と、置き換えた文字を反映したもの。</summary>
public sealed record PrintSource(string Name, string Category, string Description, string Output, string Problem, LadderDiagram? Ladder, List<PrintTable> Tables)
{
    public static PrintSource Of(MainViewModel vm)
    {
        var t = vm.Selected!.Template;
        List<PrintTable> tables = [];
        void Add(string title, string note, string[] columns, double[] widths, IEnumerable<(string, string[])> rows)
        {
            if (rows.ToList() is { Count: > 0 } list) tables.Add(new PrintTable(title, note, columns, widths, list).WithoutEmptyColumns());
        }
        Add("デバイスとコメント", vm.Values.Count == 0 ? "" : "変数の値: " + string.Join("、", vm.Values.Select(v => $"{v.Label} = {(v.Value.Length > 0 ? v.Value : "未入力")}{(v.Kind.Length > 0 && v.Kind != "全体" ? $" ({v.Kind})" : "")}")),
            ["変数", "デバイス", "コメント"], [1.2, 1.2, 3],
            vm.Rows.Where(r => r.Entry.IsUsed).Select(r => (r.Group, new[] { r.Label, r.Device, r.Comment })));
        if (vm.UseDevices)
            Add("実デバイスの割り付け", "", ["ラベル", "デバイス", "データ型", "コメント"], [1.6, 1, 1.3, 2.2],
                vm.Assigns.Select(a => (a.Group, new[] { a.Name, a.Device, a.DataType, a.Comment })));
        if (vm.HasLabels)
            Add(vm.LabelHeader == "FB" ? "FBのインスタンス" : "ラベル", vm.LabelNote, ["ラベル名", "データ型", "クラス", "割付け", "初期値", "定数", "コメント"], [1.4, 1.6, 1.2, 0.9, 0.8, 0.8, 2],
                vm.ShownLabels.SelectMany(r => Elements(r.Definition).Prepend(("", [r.Name, r.DataType, r.Class, r.Device, r.Initial, r.Constant, r.Comment]))));
        if (vm.HasStructs)
            Add("構造体", vm.StructNote.Split('\n')[0], ["メンバ", "データ型", "クラス", "初期値", "定数", "コメント"], [1.4, 1.6, 1.2, 0.8, 0.8, 2],
                vm.StructRows.Select(r => (r.Group, new[] { r.Name, r.DataType, r.Class, r.Initial, r.Constant, r.Comment })));
        return new(t.Name, t.Category, string.Join("\n", t.Links.Select(l => "参考: " + l).Prepend(t.Description).Where(s => s.Length > 0)), vm.UseDevices ? "実デバイスで出力" : "", vm.Problem, vm.Diagram is { Circuits.Count: > 0 } d ? d : null, tables);
    }

    /// <summary>要素のコメントのある配列は、要素も1行ずつ出す。</summary>
    private static IEnumerable<(string, string[])> Elements(LabelDefinition d) => LabelElements.Comments(d)
        .Select((c, i) => ("", new[] { $"{d.Name}[{LabelElements.RangeOf(d.DataType)!.Value.First + i}]", "", "", "", "", "", c })).Where(r => r.Item2[6].Length > 0);
}

/// <summary>印刷する1ページ。画面の見本、PDF、プリンタのどれも、これを描く。大きさの単位は 1/96 インチ。</summary>
public class PrintPage : Control
{
    internal List<Action<DrawingContext>> Items { get; } = [];

    public PrintPage(Size size) => (Width, Height) = (size.Width, size.Height);

    /// <summary>
    /// 文字を線の形で描く。PDFに使う。文字のまま出すと、日本語のフォントが丸ごと入って数十MBになるため。
    /// </summary>
    public bool Outlines { get; set; }
    /// <summary>PDFとプリンタへ出すときの大きさ。画面では 1。</summary>
    public double Zoom { get; set; } = 1;
    private static bool _outlines; // 描いている間だけ使う。画面のスレッドでしか描かない

    public override void Render(DrawingContext g)
    {
        using var zoom = g.PushTransform(Matrix.CreateScale(Zoom, Zoom));
        _outlines = Outlines;
        try
        {
            g.FillRectangle(Brushes.White, new Rect(0, 0, Width, Height));
            foreach (var item in Items) item(g);
        }
        finally { _outlines = false; }
    }

    /// <param name="labels">ラベルの色にする場所</param>
    public static void DrawText(DrawingContext g, FormattedText t, Point at, string text, IBrush brush, IEnumerable<(int Start, int Length)>? labels = null)
    {
        if (!_outlines) { g.DrawText(t, at); return; }
        if (text.Length == 0 || t.BuildGeometry(at) is not { } shape) return;
        void Part(int start, int end, IBrush color)
        {
            if (end <= start || t.BuildHighlightGeometry(at, start, end - start) is not { } area) return;
            using var _ = g.PushGeometryClip(area);
            g.DrawGeometry(color, null, shape);
        }
        var spans = labels?.OrderBy(l => l.Start).ToList() ?? [];
        if (spans.Count == 0) { g.DrawGeometry(brush, null, shape); return; }
        var from = 0;
        foreach (var (start, length) in spans)
        {
            Part(from, start, brush);
            Part(start, from = start + length, LadderView.LabelBrush);
        }
        Part(from, text.Length, brush);
    }
}

/// <summary>内容をページに並べる。</summary>
public class PrintLayout
{
    private const double Mm = 96 / 25.4, Margin = 13 * Mm, FooterHeight = 24, Cell = 4;
    /// <summary>これより大きくしない。画面と同じ大きさでは、紙では大きすぎるため。</summary>
    private const double MaxScale = 0.8;

    private static readonly IBrush Gray = new SolidColorBrush(Color.Parse("#555555")), Head = new SolidColorBrush(Color.Parse("#E6EAEE")),
        GroupBack = new SolidColorBrush(Color.Parse("#F4F6F8")), Red = new SolidColorBrush(Color.Parse("#B3261E"));
    private static readonly IPen Grid = new Pen(new SolidColorBrush(Color.Parse("#9AA3AD")), 0.6), Rule = new Pen(Brushes.Black, 1);

    private readonly PrintSource _source;
    private readonly Size _size;
    private readonly List<PrintPage> _pages = [];
    private double _y;

    private double Right => _size.Width - Margin;
    private double Bottom => _size.Height - Margin - FooterHeight;
    private double ContentWidth => _size.Width - Margin * 2;

    /// <summary>用紙の大きさ (ミリ)。</summary>
    public static (double Width, double Height) PaperSize(string paper, bool landscape)
    {
        var (w, h) = paper == "A3" ? (297.0, 420.0) : (210.0, 297.0);
        return landscape ? (h, w) : (w, h);
    }

    private PrintLayout(PrintSource source, Size size) => (_source, _size) = (source, size);

    /// <param name="tables">出す表の題名</param>
    public static List<PrintPage> Create(PrintSource source, PrintSettings settings, bool ladder, ICollection<string> tables)
    {
        var (w, h) = PaperSize(settings.Paper, settings.Landscape);
        var layout = new PrintLayout(source, new(w * Mm, h * Mm));
        layout.NewPage();
        if (ladder && source.Ladder != null) layout.AddLadder(source.Ladder);
        foreach (var t in source.Tables.Where(t => tables.Contains(t.Title))) layout.AddTable(t);
        layout.AddFooters();
        return layout._pages;
    }

    private void NewPage()
    {
        _pages.Add(new(_size));
        _y = Margin;
        var date = Text(DateTime.Now.ToString("yyyy/MM/dd HH:mm"), 9.5, 200, Gray);
        Put(date, Right - date.Width, _y + 2);
        if (_pages.Count > 1)
        {
            var small = Text(_source.Name, 11, ContentWidth - date.Width - 12, Brushes.Black, bold: true, lines: 1);
            Put(small, Margin, _y);
            _y += small.Height + 3;
        }
        else
        {
            if (_source.Category.Length > 0) Line(_source.Category, 10, Gray, ContentWidth - date.Width - 12);
            Line(_source.Name, 17, Brushes.Black, _source.Category.Length > 0 ? ContentWidth : ContentWidth - date.Width - 12, bold: true);
            if (_source.Output.Length > 0) Line(_source.Output, 10, Gray, ContentWidth);
            if (_source.Description.Length > 0) Line(_source.Description, 11, Brushes.Black, ContentWidth, lines: 12);
            if (_source.Problem.Length > 0) Line("未完成: " + _source.Problem, 10, Red, ContentWidth, lines: 3);
            _y += 3;
        }
        var y = _y;
        Add(g => g.DrawLine(Rule, new(Margin, y), new(Right, y)));
        _y += 10;
    }

    private void AddLadder(LadderDiagram d)
    {
        var view = new LadderView { Diagram = d };
        var scale = Math.Min(MaxScale, ContentWidth / view.PartWidth);
        var room = Bottom - (Margin + Text("名", 11, 100, Gray, bold: true).Height + 13); // 2ページ目からの高さ
        // 横に余裕があれば、2列以上に並べて紙を減らす (A3の横など)
        const double gap = 8 * Mm;
        var width = view.PartWidth * scale;
        var columns = Math.Max(1, (int)((ContentWidth + gap) / (width + gap)));
        var (firstRows, rows) = (LadderView.RowsIn((Bottom - _y) / scale), LadderView.RowsIn(room / scale));
        var (page, end) = (0, _y);
        foreach (var part in LadderPages.Split(d, slot => slot < columns ? firstRows : rows))
        {
            for (; page < part.Slot / columns; page++) { NewPage(); end = _y; }
            var (x, y) = (Margin + part.Slot % columns * (width + gap), _y);
            Add(g =>
            {
                using var _ = g.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(x, y));
                view.DrawPart(g, part.Top, part.Bottom);
            });
            end = Math.Max(end, y + LadderView.PartHeight(part.Bottom - part.Top) * scale);
        }
        _y = end;
        _y += 14;
    }

    private void AddTable(PrintTable t)
    {
        var unit = ContentWidth / t.Widths.Sum();
        var widths = t.Widths.Select(w => w * unit).ToArray();

        Words[] Row(string[] cells, bool bold = false) => [.. cells.Select((c, i) => Text(c, 10, widths[i] - Cell * 2, Brushes.Black, bold))];
        double HeightOf(Words[] row) => row.Max(c => c.Height) + Cell * 1.5;
        void Draw(Words[] row, IBrush? back)
        {
            var (y, h) = (_y, HeightOf(row));
            Add(g =>
            {
                var x = Margin;
                for (var i = 0; i < row.Length; i++)
                {
                    g.DrawRectangle(back, Grid, new Rect(x, y, widths[i], h));
                    row[i].Draw(g, x + Cell, y + Cell * 0.75);
                    x += widths[i];
                }
            });
            _y += h;
        }
        void DrawGroup(Words text)
        {
            var (y, h) = (_y, text.Height + Cell * 1.5);
            Add(g => g.DrawRectangle(GroupBack, Grid, new Rect(Margin, y, ContentWidth, h)));
            Put(text, Margin + Cell, y + Cell * 0.75);
            _y += h;
        }

        var title = Text(t.Title, 13, ContentWidth, Brushes.Black, bold: true);
        var note = t.Note.Length > 0 ? Text(t.Note, 9.5, ContentWidth, Gray) : null;
        var head = Row(t.Columns, bold: true);
        var group = "";
        for (var i = 0; i < t.Rows.Count; i++)
        {
            var row = Row(t.Rows[i].Cells);
            var newGroup = t.Rows[i].Group != group;
            group = t.Rows[i].Group;
            // 見出しだけがページの終わりに残らないよう、最初の行までまとめて入るかを見る
            var groupText = group.Length > 0 ? Text(group, 10, ContentWidth - Cell * 2, Brushes.Black, bold: true) : null;
            var groupHeight = groupText != null ? groupText.Height + Cell * 1.5 : 0;
            var need = HeightOf(row) + (newGroup ? groupHeight : 0) + (i == 0 ? title.Height + 4 + (note != null ? note.Height + 4 : 0) + HeightOf(head) : 0);
            var breaks = _y + need > Bottom && _pages[^1].Items.Count > 2;
            if (breaks) NewPage();
            if (i == 0)
            {
                Put(title, Margin, _y);
                _y += title.Height + 4;
                if (note != null) { Put(note, Margin, _y); _y += note.Height + 4; }
            }
            if (i == 0 || breaks) Draw(head, Head);
            if (groupText != null && (newGroup || breaks)) DrawGroup(groupText);
            Draw(row, null);
        }
        _y += 16;
    }

    private void AddFooters()
    {
        for (var i = 0; i < _pages.Count; i++)
        {
            var text = Text($"{i + 1} / {_pages.Count}", 10, 100, Gray);
            _pages[i].Items.Add(g => text.Draw(g, (_size.Width - text.Width) / 2, _size.Height - Margin - text.Height));
        }
    }

    private void Add(Action<DrawingContext> draw) => _pages[^1].Items.Add(draw);
    private void Put(Words text, double x, double y) => Add(g => text.Draw(g, x, y));
    private void Line(string text, double size, IBrush brush, double width, bool bold = false, int lines = 2)
    {
        var t = Text(text, size, width, brush, bold, lines);
        Put(t, Margin, _y);
        _y += t.Height + 2;
    }

    /// <summary>並べる文字。</summary>
    private sealed record Words(FormattedText Text, string Content, IBrush Brush)
    {
        public double Width => Text.Width;
        public double Height => Text.Height;
        public void Draw(DrawingContext g, double x, double y) => PrintPage.DrawText(g, Text, new(x, y), Content, Brush);
    }

    private static Words Text(string text, double size, double width, IBrush brush, bool bold = false, int lines = 30) =>
        new(new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(LadderView.TextFamily, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, brush)
        { MaxTextWidth = Math.Max(1, width), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis }, text, brush);
}
