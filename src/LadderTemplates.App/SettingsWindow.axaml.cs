using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LadderTemplates.Core;

namespace LadderTemplates.App;

public partial class SettingsWindow : Window
{
    private readonly TemplateStore? _store;
    private string _folder = ""; // 選んだ保存場所。空なら初期値

    public SettingsWindow() => InitializeComponent();

    public SettingsWindow(AppSettings s, TemplateStore store) : this()
    {
        _store = store;
        IqF.IsChecked = s.Series == PlcSeries.IqF;
        IqR.IsChecked = s.Series == PlcSeries.IqR;
        _folder = s.TemplateFolder;
        Folder.Text = store.TemplateFolder;
        if (Environment.GetEnvironmentVariable("LADDER_TEMPLATE_DIR") is { Length: > 0 })
        {
            Change.IsEnabled = Default.IsEnabled = false;
            FolderNote.Text = "環境変数 LADDER_TEMPLATE_DIR で決めてあるので、ここでは変えられません。";
        }
        Probe.IsEnabled = GxClipboard.IsSupported;
    }

    private void Save_Click(object? sender, RoutedEventArgs e) => Close(new AppSettings
    {
        Series = IqR.IsChecked == true ? PlcSeries.IqR : PlcSeries.IqF,
        TemplateFolder = _folder,
    });

    private async void Change_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var found = await StorageProvider.OpenFolderPickerAsync(new() { Title = "テンプレートの保存場所" });
            if (found.Count > 0 && found[0].TryGetLocalPath() is { } path) Folder.Text = _folder = path;
        }
        catch (Exception ex) { await Dialogs.Message(this, "フォルダを選べませんでした", ex.Message); }
    }

    private void Default_Click(object? sender, RoutedEventArgs e)
    {
        _folder = "";
        Folder.Text = Path.Combine(App.ExeFolder, TemplateLocation.FolderName);
    }

    private async void Open_Click(object? sender, RoutedEventArgs e)
    {
        try { await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(_store!.TemplateFolder)); }
        catch (Exception ex) { await Dialogs.Message(this, "フォルダを開けませんでした", ex.Message); }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);

    private void Probe_Click(object? sender, RoutedEventArgs e)
    {
        try { ProbeResult.Text = "保存しました: " + GxClipboard.SaveRecord(this, _store!.OutputFolder); }
        catch (Exception ex) { ProbeResult.Text = "保存できませんでした: " + ex.Message; }
        ProbeResult.IsVisible = true;
    }
}
