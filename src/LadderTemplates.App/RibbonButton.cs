using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace LadderTemplates.App;

/// <summary>上のリボンに並べる、絵と文字のボタン。絵は 24×24 の線で書く。</summary>
public class RibbonButton : Button
{
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<RibbonButton, string>(nameof(Text), "");
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Icon { set => _icon.Data = StreamGeometry.Parse(value); }

    private readonly Path _icon = new() { Width = 24, Height = 24, StrokeThickness = 1.6, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center };

    protected override Type StyleKeyOverride => typeof(Button);

    public RibbonButton()
    {
        Classes.Add("ribbon");
        _icon[!Shape.StrokeProperty] = this[!ForegroundProperty];
        Content = new StackPanel
        {
            Spacing = 4,
            Children = { _icon, new TextBlock { [!TextBlock.TextProperty] = this[!TextProperty], FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center } },
        };
    }
}
