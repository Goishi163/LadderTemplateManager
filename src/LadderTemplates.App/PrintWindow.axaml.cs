using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>印刷の画面。右の見本と同じものを、PDFかプリンタに出す。</summary>
public partial class PrintWindow : Window
{
    private readonly PrintSource _source;
    private readonly PrintSettings _settings;
    private readonly CheckBox? _ladder;
    private readonly List<CheckBox> _tables = [];
    private List<PrintPage> _pages = [];
    private readonly bool _loaded;

    public PrintWindow() : this(new("", "", "", "", "", null, []), new()) { }

    public PrintWindow(PrintSource source, PrintSettings settings)
    {
        InitializeComponent();
        (_source, _settings) = (source, settings);
        CheckBox Check(string text)
        {
            var box = new CheckBox { Content = text, IsChecked = true, MinHeight = 28 };
            box.IsCheckedChanged += Option_Changed;
            Contents.Children.Add(box);
            return box;
        }
        if (source.Ladder != null) _ladder = Check("ラダー");
        foreach (var t in source.Tables) _tables.Add(Check(t.Title));
        Paper.ItemsSource = new[] { "A4", "A3" };
        Paper.SelectedItem = settings.Paper == "A3" ? "A3" : "A4";
        (Portrait.IsChecked, Landscape.IsChecked) = (!settings.Landscape, settings.Landscape);
        LoadPrinters();
        _loaded = true;
        Rebuild();
    }

    private void LoadPrinters()
    {
        List<string> names = [];
        try { if (OperatingSystem.IsWindows()) names = PrintOutput.Printers(); }
        catch (Exception e) { Show("プリンタの一覧を読めません。PDFには保存できます。\n" + e.Message, error: true); }
        Printer.ItemsSource = names;
        Printer.SelectedItem = names.Contains(_settings.Printer) ? _settings.Printer : names.FirstOrDefault();
        Printer.IsEnabled = Copies.IsEnabled = names.Count > 0;
    }

    private void Option_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_loaded || sender is RadioButton { IsChecked: false }) return;
        (_settings.Paper, _settings.Landscape) = ((string)Paper.SelectedItem!, Landscape.IsChecked == true);
        Rebuild();
    }

    private void Rebuild()
    {
        var tables = _tables.Where(b => b.IsChecked == true).Select(b => (string)b.Content!).ToList();
        var ladder = _ladder?.IsChecked == true;
        _pages = PrintLayout.Create(_source, _settings, ladder, tables);
        Preview.Children.Clear();
        foreach (var p in _pages)
            Preview.Children.Add(new Viewbox { MaxWidth = p.Width, Child = new Border { Child = p, BoxShadow = BoxShadows.Parse("0 2 8 0 #60000000") } });
        PageCount.Text = $"{_pages.Count}ページ";
        UpdateButtons(ladder || tables.Count > 0);
    }

    private void UpdateButtons(bool enabled)
    {
        PdfButton.IsEnabled = enabled;
        PrintButton.IsEnabled = enabled && Printer.IsEnabled;
    }

    private void Show(string text, bool error = false) =>
        (Message.Text, Message.Foreground) = (text, error ? Brushes.Firebrick : Brushes.DarkGreen);

    private async void Pdf_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var name = string.Concat(_source.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "PDFに保存", SuggestedFileName = name + ".pdf", DefaultExtension = "pdf", ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file == null) return;
            // 途中で失敗しても、前のPDFを壊さないように、できてから書く
            using var data = new MemoryStream();
            await PrintOutput.WritePdf(data, _pages, _source.Name);
            await using (var s = await file.OpenWriteAsync())
            {
                s.SetLength(0);
                await s.WriteAsync(data.ToArray());
            }
            Show($"PDFに保存しました: {file.Name}");
        }
        catch (Exception ex) { Show("PDFに保存できません。同じ名前のPDFを開いているときは、閉じてからもう一度保存してください。\n" + ex.Message, error: true); }
    }

    private async void Print_Click(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || Printer.SelectedItem is not string printer) return;
        _settings.Printer = printer;
        UpdateButtons(false);
        Show("プリンタへ送っています...");
        try
        {
            var sent = await PrintOutput.Print(_pages, _source.Name, printer, _settings.Paper, _settings.Landscape, (int)(Copies.Value ?? 1));
            Show(sent ? $"プリンタへ送りました: {printer}" : "印刷をやめました。");
        }
        catch (Exception ex) { Show("印刷できません。\n" + ex.Message, error: true); }
        UpdateButtons(true);
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
