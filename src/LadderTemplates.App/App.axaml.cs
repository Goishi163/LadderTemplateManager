using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LadderTemplates.Core;

namespace LadderTemplates.App;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 環境変数を設定すると、テンプレートも設定もすべてその中に置く (確認用)
            var dir = Environment.GetEnvironmentVariable("LADDER_TEMPLATE_DIR");
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose; // 使い方の画面だけが残らないようにする
            desktop.MainWindow = new MainWindow { DataContext = string.IsNullOrEmpty(dir) ? Create() : new MainViewModel(new TemplateStore(dir)) };
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static string ExeFolder => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    private static MainViewModel Create()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LadderTemplates");
        var s = TemplateStore.LoadSettings(root);
        var location = TemplateLocation.Resolve(ExeFolder, root, s.TemplateFolder, s.LastFolder, Path.GetTempPath());
        return new MainViewModel(new TemplateStore(root, location.Folder), location);
    }
}
