using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LadderTemplates.App;

public partial class ImportGuideWindow : Window
{
    public ImportGuideWindow() => InitializeComponent();
    public ImportGuideWindow(string path) : this() => PathBox.Text = path;
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
