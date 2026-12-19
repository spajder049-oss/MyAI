using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

static class Dialogs
{
    public static async Task<bool> Confirm(Window owner, string title, string text, string okText = "Разрешить")
    {
        var dlg = new Window
        {
            Title = title,
            Width = 620,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };
        var msg = new SelectableTextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(16) };
        var ok = new Button { Content = okText };
        var no = new Button { Content = "Отмена" };
        ok.Click += (_, _) => dlg.Close(1);
        no.Click += (_, _) => dlg.Close(0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(16, 0, 16, 16) };
        row.Children.Add(ok); row.Children.Add(no);
        var box = new StackPanel();
        box.Children.Add(msg); box.Children.Add(row);
        dlg.Content = box;
        return await dlg.ShowDialog<int>(owner) == 1;
    }
}
