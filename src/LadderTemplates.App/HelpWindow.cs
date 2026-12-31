using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;

namespace LadderTemplates.App;

/// <summary>
/// 使い方の画面。文章は Help.txt に書き、EXE の中に入れる (ネットにつながらない PC でも見られるようにするため)。
/// 書き方: 「# 」は左の一覧の項目、「## 」は見出し、「1. 」は手順、「- 」は箇条書き、「! 」は注意、「| a | b |」は表 (最初の行が見出し)。
/// </summary>
public class HelpWindow : Window
{
    private static HelpWindow? _open;
    private readonly ListBox _topics = new() { Background = Brushes.Transparent };

    /// <summary>開いていれば、その画面を前に出す。作業しながら見られるよう、ほかの画面は止めない。</summary>
    public static void Open(string? topic = null)
    {
        if (_open == null)
        {
            _open = new HelpWindow();
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        else if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
        _open.Select(topic);
        _open.Activate();
    }

    private HelpWindow()
    {
        Title = "使い方"; Width = 960; Height = 720; MinWidth = 640; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brush.Parse("#F3F5F7");
        SideBySide.FitToScreen(this);

        var page = new ScrollViewer();
        _topics.ItemsSource = Load().Select(t => new ListBoxItem { Content = t.Title, Tag = t.Lines, Padding = new(12, 8) }).ToList();
        _topics.SelectionChanged += (_, _) =>
        {
            if (_topics.SelectedItem is not ListBoxItem { Tag: List<string> lines } item) return;
            page.Content = CreatePage((string)item.Content!, lines);
            page.Offset = default;
        };
        var left = new Border { Classes = { "panel" }, ClipToBounds = true, Child = _topics };
        var right = new Border { Classes = { "panel" }, ClipToBounds = true, Child = page, [Grid.ColumnProperty] = 2 };
        Content = new Grid { ColumnDefinitions = new("240,10,*"), Margin = new(12), Children = { left, right } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void Select(string? topic)
    {
        var items = _topics.Items.OfType<ListBoxItem>().ToList();
        _topics.SelectedItem = items.FirstOrDefault(i => (string)i.Content! == topic) ?? _topics.SelectedItem ?? items[0];
    }

    private static List<(string Title, List<string> Lines)> Load()
    {
        using var reader = new StreamReader(AssetLoader.Open(new Uri("avares://LadderTemplateManager/Help.txt")));
        var topics = new List<(string, List<string> Lines)>();
        foreach (var line in reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0))
            if (line.StartsWith("# ")) topics.Add((line[2..], []));
            else topics[^1].Lines.Add(line);
        return topics;
    }

    private static StackPanel CreatePage(string title, List<string> lines)
    {
        var page = new StackPanel { Margin = new(28, 20, 28, 28), Spacing = 8, MaxWidth = 720, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        page.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.Bold, Margin = new(0, 0, 0, 4) });
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.StartsWith("## "))
                page.Children.Add(new TextBlock { Text = line[3..], FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse("#0B5CAD"), Margin = new(0, 14, 0, 0) });
            else if (line.StartsWith("! "))
                page.Children.Add(new Border
                {
                    Background = Brush.Parse("#FFF6DD"), BorderBrush = Brush.Parse("#E0A800"), BorderThickness = new(4, 0, 0, 0), Padding = new(12, 8), Margin = new(0, 4),
                    Child = Item(new TextBlock { Text = "注意", FontWeight = FontWeight.Bold, Foreground = Brush.Parse("#8A5A00") }, line[2..], 44),
                });
            else if (line.StartsWith("- "))
                page.Children.Add(Item(new TextBlock { Text = "・", LineHeight = 23 }, line[2..], 20));
            else if (line.StartsWith('|'))
            {
                var rows = lines.Skip(i).TakeWhile(l => l.StartsWith('|')).Select(l => l.Trim('|', ' ').Split('|', StringSplitOptions.TrimEntries)).ToList();
                page.Children.Add(Table(rows));
                i += rows.Count - 1;
            }
            else if (line.IndexOf(". ", StringComparison.Ordinal) is var dot and > 0 && int.TryParse(line[..dot], out var number))
                page.Children.Add(Item(new Border
                {
                    Width = 22, Height = 22, CornerRadius = new(11), Background = Brush.Parse("#0B5CAD"), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                    Child = new TextBlock { Text = number.ToString(), Foreground = Brushes.White, FontSize = 12, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                }, line[(dot + 2)..], 32));
            else page.Children.Add(Body(line));
        }
        return page;
    }

    private static SelectableTextBlock Body(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 23 };

    /// <summary>左に印、右に文章を置く。</summary>
    private static Grid Item(Control mark, string text, double width)
    {
        mark.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        var body = Body(text);
        Grid.SetColumn(body, 1);
        return new Grid { ColumnDefinitions = new($"{width},*"), Children = { mark, body } };
    }

    private static Border Table(List<string[]> rows)
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), RowDefinitions = new(string.Join(",", rows.Select(_ => "Auto"))) };
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < 2; c++)
            {
                var text = Body(rows[r][c]);
                if (r == 0) text.FontWeight = FontWeight.SemiBold;
                var cell = new Border
                {
                    Child = text, Padding = new(10, 5), Background = r == 0 ? Brush.Parse("#EAF2FB") : null,
                    BorderBrush = Brush.Parse("#D5D9DE"), BorderThickness = new(c == 0 ? 0 : 1, r == 0 ? 0 : 1, 0, 0),
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        return new Border { BorderBrush = Brush.Parse("#D5D9DE"), BorderThickness = new(1), Margin = new(0, 4), Child = grid };
    }
}
