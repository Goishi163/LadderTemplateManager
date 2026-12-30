using Avalonia.Controls;
using Avalonia.Interactivity;
using LadderTemplates.Core;

namespace LadderTemplates.App;

public partial class SettingsWindow : Window
{
    private readonly TemplateStore? _store;

    public SettingsWindow() => InitializeComponent();

    public SettingsWindow(AppSettings s, TemplateStore store) : this()
    {
        _store = store;
        IqF.IsChecked = s.Series == PlcSeries.IqF;
        IqR.IsChecked = s.Series == PlcSeries.IqR;
        ModuleInfo.Text = s.ModuleInfo;
        ModuleInfo.Watermark = s.EffectiveModuleInfo;
        Folder.Text = store.TemplateFolder;
        Probe.IsEnabled = GxClipboard.IsSupported;
    }

    private void Save_Click(object? sender, RoutedEventArgs e) => Close(new AppSettings
    {
        Series = IqR.IsChecked == true ? PlcSeries.IqR : PlcSeries.IqF,
        ModuleInfo = ModuleInfo.Text?.Trim() ?? "",
    });

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);

    private void Probe_Click(object? sender, RoutedEventArgs e)
    {
        try { ProbeResult.Text = "保存しました: " + GxClipboard.SaveRecord(this, _store!.OutputFolder); }
        catch (Exception ex) { ProbeResult.Text = "保存できませんでした: " + ex.Message; }
        ProbeResult.IsVisible = true;
    }
}
