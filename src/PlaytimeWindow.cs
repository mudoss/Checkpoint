using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Checkpoint;

// Oyun başlama ve süre bildirimi: oyunun başlık görseliyle birlikte gösterilir.
public sealed class PlaytimeWindow : Window
{
    private static readonly System.Collections.Generic.List<PlaytimeWindow> Open = new();

    private readonly DispatcherTimer _closeTimer;
    private readonly TimeSpan _duration;

    public PlaytimeWindow(Game game, string title, string description, double scale, int durationMs)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;

        _duration = TimeSpan.FromMilliseconds(durationMs > 0 ? durationMs : 6000);

        var cardWidth = 460 * scale;
        var headerHeight = 220 * scale;

        var root = new Border
        {
            Width = cardWidth,
            CornerRadius = new CornerRadius(16 * scale),
            Background = new SolidColorBrush(Color.FromRgb(20, 22, 28)),
            ClipToBounds = true,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        root.RenderTransform = new ScaleTransform(0, 0);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(headerHeight) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Image
        {
            Width = cardWidth,
            Height = headerHeight,
            Stretch = Stretch.UniformToFill,
        };
        if (game.Banner is string banner && banner.Length > 0)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(banner, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                header.Source = bmp;
            }
            catch { }
        }
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        var info = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(16 * scale),
        };
        info.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 18 * scale,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4 * scale),
        });
        info.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 14 * scale,
            Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        });
        Grid.SetRow(info, 1);
        grid.Children.Add(info);

        root.Child = grid;
        Content = root;
        Opacity = 0;
        _closeTimer = new DispatcherTimer { Interval = _duration };
        _closeTimer.Tick += (_, _) => { _closeTimer.Stop(); CloseAnimated(); };
    }

    public static void Show(Game game, string title, string description, double scale = 1, int durationMs = 6000)
    {
        var window = new PlaytimeWindow(game, title, description, scale, durationMs);
        while (Open.Count >= 2) Remove(Open[0]);
        Open.Add(window);
        window.Closed += (_, _) => Open.Remove(window);
        window.Show();
        window.UpdateLayout();

        var area = SystemParameters.WorkArea;
        var w = window.ActualWidth > 0 ? window.ActualWidth : 460 * scale;
        var h = window.ActualHeight > 0 ? window.ActualHeight : 260 * scale;
        window.Left = area.Left + (area.Width - w) / 2;
        window.Top = area.Top + 16;

        var root = window.Content as FrameworkElement;
        var st = root?.RenderTransform as ScaleTransform;
        var inAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        if (st != null)
        {
            st.BeginAnimation(ScaleTransform.ScaleXProperty, inAnim);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, inAnim);
        }
        window.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)));
        window._closeTimer.Start();
    }

    private void CloseAnimated()
    {
        var root = Content as FrameworkElement;
        var st = root?.RenderTransform as ScaleTransform;
        var outAnim = new DoubleAnimation(1, 0.85, TimeSpan.FromMilliseconds(300))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        if (st != null)
        {
            st.BeginAnimation(ScaleTransform.ScaleXProperty, outAnim);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, outAnim);
        }
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    private static void Remove(PlaytimeWindow w)
    {
        if (Open.Remove(w)) w.Close();
    }
}
