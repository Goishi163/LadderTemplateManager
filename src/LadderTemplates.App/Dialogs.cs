using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace LadderTemplates.App;

public static class Dialogs
{
    public static Task Message(Window owner, string title, string text) => Show(owner, title, text, "閉じる", null);

    public static Task<bool> Confirm(Window owner, string title, string text, string yes, string no = "キャンセル") => Show(owner, title, text, yes, no);

    private static async Task<bool> Show(Window owner, string title, string text, string yes, string? no)
    {
        var w = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var ok = new Button { Content = yes };
        ok.Click += (_, _) => w.Close(true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok } };
        if (no != null)
        {
            var cancel = new Button { Content = no, IsCancel = true, IsDefault = true };
            cancel.Click += (_, _) => w.Close(false);
            buttons.Children.Add(cancel);
        }
        else ok.IsCancel = ok.IsDefault = true;
        w.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 18,
            Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, buttons },
        };
        return await w.ShowDialog<bool?>(owner) == true;
    }
}
