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
            // 保存先は環境変数で変更できる (共有フォルダを使う場合など)
            var root = Environment.GetEnvironmentVariable("LADDER_TEMPLATE_DIR") is { Length: > 0 } dir ? dir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LadderTemplates");
            desktop.MainWindow = new MainWindow { DataContext = new MainViewModel(new TemplateStore(root)) };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
