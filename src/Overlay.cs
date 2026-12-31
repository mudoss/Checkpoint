using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Checkpoint;

// Başarım paneli: kısayolla veya kontrolcüyle açılır; klavye, fare ve kontrolcüyle gezilir.
public sealed class Overlay : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);

    // Sıra Ayarlar'daki düğmelerle aynı: Shift+Tab, Ctrl+Shift+K, Ctrl+Shift+O, F8
    private static readonly (uint Mod, uint Key)[] Keys = { (4, 0x09), (6, 0x4B), (6, 0x4F), (0, 0x77) };
    private static HwndSource? _source;
    private const int WhKeyboardLl = 13;
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    private delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    private static HookProc? _hookProc;
    private static IntPtr _hook;
    private static Action? _hookPressed;
    private static Func<bool>? _hookActive;
    private static bool _tabHeld;

    private const double BaseWidth = 420;
    private const double BaseHeight = 620;

    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _count = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 0, 0) };
    private readonly TextBlock _hint = new() { FontSize = 11, Margin = new Thickness(0, 4, 0, 8), TextWrapping = TextWrapping.Wrap };
    private readonly ListBox _list = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
    private readonly StackPanel _detail = new() { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _detailName = new() { FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detailDesc = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _detailInfo = new() { FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Border _card;
    private readonly Border _resize;
    private readonly ContextMenu _menu = new();
    private readonly MenuItem _markItem = new();
    private readonly MenuItem _lockItem = new();
    private readonly MenuItem _clearItem = new();
    private Game? _game;
    private Achievement? _contextAchievement;
    private IntPtr _previous;
    private bool _interactive = true;

    // Panelden manuel işaret değişince haber verir: (oyun, başarım, açıldı mı; null = işaret silindi).
    public event Action<Game, string, bool?>? Changed;
    // Panel görünürlüğü değişince haber verir (kontrolcü durumu için).
    public event Action? VisibilityChanged;

    public Overlay()
    {
        // Renkler kaynaktan dinamik alınır: tema değişince panel de güncellenir.
        SetResourceReference(ForegroundProperty, "Text");
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _detailDesc.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _detailInfo.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = true;
        _list.ItemTemplate = (DataTemplate)Application.Current.Resources["AchRow"];
        _list.ItemContainerStyle = (Style)Application.Current.Resources["Row"];
        // Tüm satırlar baştan oluşur; aşağı kaydırınca ikonların yüklenmemesi sorununu önler.
        VirtualizingPanel.SetIsVirtualizing(_list, false);
        _list.SelectionChanged += (_, _) => ShowDetail();
        // Uygulamanın diğer sağ tık menüleriyle aynı görünüm.
        _menu.Style = (Style)Application.Current.Resources["CardMenu"];
        foreach (var item in new[] { _markItem, _lockItem, _clearItem }) item.Style = (Style)Application.Current.Resources["CardItem"];
        _clearItem.Tag = "Last";
        _list.ContextMenu = _menu;
        _list.ContextMenuOpening += OnMenuOpening;
        _markItem.Click += (_, _) => SetManual(true);
        _lockItem.Click += (_, _) => SetManual(false);
        _clearItem.Click += (_, _) => ClearManual();
        _menu.Items.Add(_markItem);
        _menu.Items.Add(_lockItem);
        _menu.Items.Add(_clearItem);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        SmoothScroll.Attach(_list, 0.4d);
        _detail.Children.Add(_detailName);
        _detail.Children.Add(_detailDesc);
        _detail.Children.Add(_detailInfo);
        // Ad solda, sayaç aynı hizada sağda.
        var header = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        DockPanel.SetDock(_count, Dock.Right); header.Children.Add(_count);
        header.Children.Add(_title);
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (!_interactive || e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch (InvalidOperationException) { }
            var s = Settings.Current;
            s.OverlayLeft = (int)Math.Round(Left);
            s.OverlayTop = (int)Math.Round(Top);
            s.Save();
        };
        var panel = new DockPanel();
        DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
        DockPanel.SetDock(_hint, Dock.Top); panel.Children.Add(_hint);
        DockPanel.SetDock(_detail, Dock.Bottom); panel.Children.Add(_detail);
        panel.Children.Add(_list);
        _card = new Border { Child = panel, Padding = new Thickness(16) };
        _card.SetResourceReference(Border.BackgroundProperty, "Bg");
        _card.SetResourceReference(Border.CornerRadiusProperty, "R14");
        // Sağ alt köşeden sürükleyerek boyutlandırma.
        _resize = new Border { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = Cursors.SizeNWSE, Opacity = 0.55 };
        _resize.SetResourceReference(Border.BackgroundProperty, "Accent");
        _resize.SetResourceReference(Border.CornerRadiusProperty, "R14_0_14_0");
        Point start = default;
        Size startSize = default;
        var sizing = false;
        _resize.MouseLeftButtonDown += (_, e) =>
        {
            if (!_interactive) return;
            sizing = true; start = e.GetPosition(this); startSize = new Size(Width, Height);
            _resize.CaptureMouse(); e.Handled = true;
        };
        _resize.MouseMove += (_, e) =>
        {
            if (!sizing) return;
            var p = e.GetPosition(this);
            Width = Math.Max(300, startSize.Width + (p.X - start.X));
            Height = Math.Max(240, startSize.Height + (p.Y - start.Y));
            Position();
        };
        _resize.MouseLeftButtonUp += (_, e) =>
        {
            if (!sizing) return;
            sizing = false; _resize.ReleaseMouseCapture();
            var s = Settings.Current;
            s.OverlayWidth = (int)Math.Round(Width);
            s.OverlayHeight = (int)Math.Round(Height);
            s.Save();
            e.Handled = true;
        };
        var root = new Grid();
        root.Children.Add(_card);
        root.Children.Add(_resize);
        Content = root;
        PreviewKeyDown += OnKey;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // TOOLWINDOW
        SetInteractive(_interactive);
    }

    // Tıklama modu: açıkken panel fareyi alır; kapalıyken tıklamalar oyuna geçer.
    private void SetInteractive(bool on)
    {
        _interactive = on;
        ShowActivated = on;
        _resize.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero)
        {
            var style = GetWindowLong(h, -20) | 0x80;
            if (on) style &= ~(0x20 | 0x08000000);
            else style |= 0x20 | 0x08000000; // TRANSPARENT | NOACTIVATE
            SetWindowLong(h, -20, style);
        }
        if (on && IsVisible) { Activate(); _list.Focus(); }
    }

    public void ToggleInteractive()
    {
        if (!IsVisible) return;
        SetInteractive(!_interactive);
    }

    private static Rect Area()
    {
        var s = Settings.Current;
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (screens.Length <= 1) return SystemParameters.WorkArea;
        var idx = Math.Clamp(s.OverlayMonitor, 0, screens.Length - 1);
        if (idx == 0) return SystemParameters.WorkArea;
        // Fiziksel pikseli WPF birimine çevirmek için birincil ekran oranı kullanılır.
        var k = SystemParameters.WorkArea.Width / Math.Max(1.0, screens[0].WorkingArea.Width);
        var wa = screens[idx].WorkingArea;
        return new Rect(wa.Left * k, wa.Top * k, wa.Width * k, wa.Height * k);
    }

    private void ApplyOpacity()
    {
        _card.Opacity = Math.Clamp(Settings.Current.OverlayOpacity, 10, 100) / 100.0;
    }

    // Ayarlardaki konum, boyut ve opaklığı uygular.
    public void ApplyLook()
    {
        var s = Settings.Current;
        var scale = new[] { 0.85, 1.0, 1.15 }[Math.Clamp(s.OverlayScale, 0, 2)];
        ApplyOpacity();
        var area = Area();
        // Uygulamanın arayüz ölçeği panel içeriğine de uygulanır.
        var ui = MainWindow.ScaleFactor(s.UiScale);
        _card.LayoutTransform = new ScaleTransform(ui, ui);
        Width = s.OverlayWidth > 0 ? s.OverlayWidth : Math.Max(300, Math.Min(area.Width - 32, BaseWidth * scale * ui));
        // Küçük ekranda yükseklik sıfırın altına düşmez.
        Height = s.OverlayHeight > 0 ? s.OverlayHeight : Math.Max(200, Math.Min(area.Height - 32, BaseHeight * scale * ui));
        Position();
    }

    private void Position()
    {
        var s = Settings.Current;
        var area = Area();
        if (s.OverlayLeft != int.MinValue && s.OverlayTop != int.MinValue)
        {
            Left = Math.Clamp(s.OverlayLeft, area.Left, Math.Max(area.Left, area.Right - Width));
            Top = Math.Clamp(s.OverlayTop, area.Top, Math.Max(area.Top, area.Bottom - Height));
            return;
        }
        var right = s.OverlayCorner is 1 or 3;
        var bottom = s.OverlayCorner is 2 or 3;
        Left = right ? area.Right - Width - 16 : area.Left + 16;
        Top = bottom ? area.Bottom - Height - 16 : area.Top + 16;
    }

    // Opaklık kaydırıcısı sürüklenirken canlı önizleme.
    public void PreviewLook()
    {
        if (!IsVisible) return;
        ApplyOpacity();
        Position();
    }

    public async Task Toggle(Game? game)
    {
        if (IsVisible) { ClosePanel(); return; }
        if (game == null) return;
        _game = game;
        _previous = GetForegroundWindow();
        ApplyLook();
        _title.Text = game.Name;
        _count.Text = "";
        _hint.Text = L.I["OverlayHint"];
        _list.ItemsSource = null;
        _detail.Visibility = Visibility.Collapsed;
        Show();
        SetInteractive(true);
        _list.Focus();
        VisibilityChanged?.Invoke();
        await Refresh(game);
    }

    private void ClosePanel()
    {
        Hide();
        // Oyun penceresine geri dön.
        if (_previous != IntPtr.Zero && _previous != new WindowInteropHelper(this).Handle && IsWindow(_previous))
            SetForegroundWindow(_previous);
        _previous = IntPtr.Zero;
        VisibilityChanged?.Invoke();
    }

    public async Task Refresh(Game game)
    {
        if (_game != game) return;
        List<Achievement> schema;
        // Ağ ve dosya işleri arka planda yapılır; panel donmaz.
        try { schema = await Task.Run(() => AchievementService.GetAsync(game, Settings.Current.AchLang, Settings.Current.ApiKey)); }
        catch (Exception e) { Log.Error($"Panel listesi alınamadı: {game.Name}", e); schema = new(); } // ağ yoksa yalnız açılanlar gösterilir
        if (_game != game) return;
        var view = Settings.Current.OverlayView;
        _list.ItemTemplate = (DataTemplate)Application.Current.Resources[view == 1 ? "AchRowCompact" : "AchRow"];
        var merged = await Task.Run(() => Tracker.Merge(schema, game));
        if (_game != game) return;
        var list = Sort(view == 2 ? merged.Where(a => a.Unlocked) : merged);
        _list.ItemsSource = list;
        _title.Text = game.Name;
        _count.Text = $"{merged.Count(a => a.Unlocked)}/{merged.Count}";
        ShowDetail();
        if (await IconCache.LocalizeAsync(schema, urgent: true) && _game == game)
        {
            _list.Items.Refresh();
            ShowDetail();
        }
    }

    // Açılanlar her sıralamada üsttedir.
    private static List<Achievement> Sort(IEnumerable<Achievement> items)
    {
        var groups = items.OrderByDescending(a => a.Unlocked);
        return (Settings.Current.OverlaySort switch
        {
            1 => groups.ThenBy(a => a.Time ?? DateTime.MaxValue),
            2 => groups.ThenBy(a => a.Percent ?? double.MaxValue),
            3 => groups.ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => groups.ThenByDescending(a => a.Time ?? DateTime.MinValue)
        }).ToList();
    }

    // Bildirimden gelindiyse oyunu ve başarımı seçer; panel kapalıysa açar.
    public async Task ShowFor(Game g, string id)
    {
        if (!IsVisible)
        {
            _game = g;
            _previous = GetForegroundWindow();
            ApplyLook();
            _title.Text = g.Name;
            _count.Text = "";
            _hint.Text = L.I["OverlayHint"];
            _list.ItemsSource = null;
            _detail.Visibility = Visibility.Collapsed;
            Show();
            SetInteractive(true);
            _list.Focus();
            VisibilityChanged?.Invoke();
            await Refresh(g);
        }
        else if (_game != g)
        {
            _game = g;
            _title.Text = g.Name;
            _count.Text = "";
            _list.ItemsSource = null;
            _detail.Visibility = Visibility.Collapsed;
            await Refresh(g);
        }
        Select(id);
    }

    public void Select(string id)
    {
        if (_list.ItemsSource is not IEnumerable<Achievement> items) return;
        var index = items.ToList().FindIndex(a => a.Is(id));
        if (index < 0) return;
        _list.SelectedIndex = index;
        SmoothScroll.Cancel(_list);
        _list.ScrollIntoView(_list.SelectedItem);
        ShowDetail();
    }

    // Seçimi bir adım kaydırır; seçim yoksa ilk ya da son başarımdan başlar.
    public void Move(int step)
    {
        if (_list.Items.Count == 0) return;
        var index = _list.SelectedIndex < 0
            ? (step > 0 ? 0 : _list.Items.Count - 1)
            : (int)Math.Clamp((long)_list.SelectedIndex + step, 0, _list.Items.Count - 1);
        _list.SelectedIndex = index;
        SmoothScroll.Cancel(_list);
        _list.ScrollIntoView(_list.SelectedItem);
    }

    public void Details()
    {
        if (_detail.Visibility == Visibility.Visible) _detail.Visibility = Visibility.Collapsed;
        else ShowDetail();
    }

    // Dil değişince panel yazıları yenilenir.
    public void RefreshTexts()
    {
        _hint.Text = L.I["OverlayHint"];
        if (_list.ItemsSource != null) _list.Items.Refresh();
        if (_detail.Visibility == Visibility.Visible) ShowDetail();
    }

    private void ShowDetail()
    {
        if (_list.SelectedItem is Achievement a && a.Id.Length > 0)
        {
            _detailName.Text = a.Name;
            var description = a.DisplayDescription;
            _detailDesc.Text = description;
            _detailDesc.Visibility = description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _detailInfo.Text = $"{a.Status}   ·   {L.I["ByRarity"]} {a.Rarity}" + (a.When.Length > 0 ? $"   ·   {a.When}" : "");
            _detail.Visibility = Visibility.Visible;
        }
        else _detail.Visibility = Visibility.Collapsed;
    }

    // Sağ tık menüsü: manuel aç, kilitle, işareti sil.
    private void OnMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _contextAchievement = (ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem)?.DataContext as Achievement;
        if (_contextAchievement == null || _game == null) { e.Handled = true; return; }
        _markItem.Header = L.I["MarkUnlocked"];
        _lockItem.Header = L.I["MarkLocked"];
        _clearItem.Header = L.I["MarkClear"];
        _markItem.Visibility = _contextAchievement.Unlocked ? Visibility.Collapsed : Visibility.Visible;
        _lockItem.Visibility = _contextAchievement.Unlocked ? Visibility.Visible : Visibility.Collapsed;
        _clearItem.Visibility = Manual.For(_game).ContainsKey(_contextAchievement.Id) ? Visibility.Visible : Visibility.Collapsed;
        _markItem.Tag = _lockItem.Tag = _clearItem.Visibility == Visibility.Visible ? null : "Last";
    }

    private void SetManual(bool unlocked)
    {
        if (_game == null || _contextAchievement is not Achievement a || a.Id.Length == 0) return;
        Manual.Set(_game, a.Id, unlocked);
        Changed?.Invoke(_game, a.Id, unlocked);
    }

    private void ClearManual()
    {
        if (_game == null || _contextAchievement is not Achievement a) return;
        Manual.Clear(_game, a.Id);
        Changed?.Invoke(_game, a.Id, null);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.I && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ToggleInteractive();
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Escape: ClosePanel(); e.Handled = true; break;
            case Key.Up: Move(-1); e.Handled = true; break;
            case Key.Down: Move(1); e.Handled = true; break;
            case Key.PageUp: Move(-5); e.Handled = true; break;
            case Key.PageDown: Move(5); e.Handled = true; break;
            case Key.Home: Move(-int.MaxValue); e.Handled = true; break;
            case Key.End: Move(int.MaxValue); e.Handled = true; break;
            case Key.Enter or Key.Space: Details(); e.Handled = true; break;
        }
    }

    public static bool Register(Action pressed, Action? interactive = null, Func<bool>? active = null)
    {
        if (_source == null)
        {
            _source = new HwndSource(new HwndSourceParameters("CheckpointKey") { ParentWindow = new IntPtr(-3) }); // yalnız ileti penceresi
            _source.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x0312)
                {
                    var id = w.ToInt32();
                    if (id == 1) pressed();
                    else if (id == 2) interactive?.Invoke();
                    handled = true;
                }
                return IntPtr.Zero;
            });
        }
        UnregisterHotKey(_source.Handle, 1);
        UnregisterHotKey(_source.Handle, 2);
        RegisterHotKey(_source.Handle, 2, 6 | 0x4000, 0x49); // Ctrl+Shift+I: tıklama modu
        var index = Math.Clamp(Settings.Current.HotKey, 0, Keys.Length - 1);
        if (index == 0)
        {
            // Shift+Tab oyunlarda sekme değiştirmek için de kullanılır: düşük seviye klavye kancasıyla yakalanır,
            // ancak yalnızca izlenen oyun öndeyken ya da panel açıkken.
            InstallHook(pressed, active);
            return _hook != IntPtr.Zero || RegisterHotKey(_source.Handle, 1, Keys[0].Mod | 0x4000, Keys[0].Key);
        }
        RemoveHook();
        var (mod, key) = Keys[index];
        return RegisterHotKey(_source.Handle, 1, mod | 0x4000, key); // MOD_NOREPEAT
    }

    private static void InstallHook(Action pressed, Func<bool>? active)
    {
        _hookPressed = pressed;
        _hookActive = active;
        if (_hook != IntPtr.Zero) return;
        _hookProc = (code, w, l) =>
        {
            if (code >= 0)
            {
                var vk = Marshal.ReadInt32(l);
                if ((w == (IntPtr)0x0100 || w == (IntPtr)0x0104) && vk == 0x09
                    && (GetAsyncKeyState(0x10) & 0x8000) != 0 && (GetAsyncKeyState(0x11) & 0x8000) == 0
                    && (GetAsyncKeyState(0x12) & 0x8000) == 0 && ((GetAsyncKeyState(0x5B) | GetAsyncKeyState(0x5C)) & 0x8000) == 0
                    && (_hookActive?.Invoke() ?? true))
                {
                    // Basılı tutunca tekrar tekrar açılmasın.
                    if (!_tabHeld)
                    {
                        _tabHeld = true;
                        Application.Current?.Dispatcher.BeginInvoke((Action)(() => _hookPressed?.Invoke()));
                    }
                    return (IntPtr)1; // tuş oyuna gitmez
                }
                if (w == (IntPtr)0x0101 && vk == 0x09) _tabHeld = false;
            }
            return CallNextHookEx(_hook, code, w, l);
        };
        _hook = SetWindowsHookEx(WhKeyboardLl, _hookProc, GetModuleHandle(null), 0);
    }

    private static void RemoveHook()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _hookProc = null;
        _hookPressed = null;
        _hookActive = null;
        _tabHeld = false;
    }
}
