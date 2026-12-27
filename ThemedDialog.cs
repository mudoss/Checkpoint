using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Checkpoint;

// Windows'un beyaz uyarı kutusu yerine temaya uyan pencere.
internal static class ThemedDialog
{
    // okCancel: true ise İptal düğmesi de görünür; dönüş değeri "Tamam" seçildiğini bildirir.
    public static bool Show(string message, bool okCancel = false)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
            ?? (Application.Current.MainWindow is { IsVisible: true } main ? main : null);
        var window = new Window
        {
            Title = "Checkpoint",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = owner == null,
            Owner = owner,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        window.SetResourceReference(Control.BackgroundProperty, "Panel");
        window.SetResourceReference(Control.ForegroundProperty, "Text");

        var title = new TextBlock { Text = "Checkpoint", FontWeight = FontWeights.SemiBold, FontSize = 15 };
        var body = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 10, 0, 18) };
        body.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = L.I.Lang == "en" ? "OK" : "Tamam", MinWidth = 90, IsDefault = true, IsCancel = !okCancel };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        ok.Click += (_, _) => window.DialogResult = true;
        buttons.Children.Add(ok);
        if (okCancel)
            buttons.Children.Add(new Button { Content = L.I.Lang == "en" ? "Cancel" : "İptal", MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) });

        var panel = new StackPanel();
        panel.Children.Add(title);
        panel.Children.Add(body);
        panel.Children.Add(buttons);
        var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(20, 16, 20, 16), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "Hover");
        frame.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) window.DragMove(); };
        frame.SetResourceReference(Border.BackgroundProperty, "Panel");
        window.Content = frame;
        return window.ShowDialog() == true;
    }
}
