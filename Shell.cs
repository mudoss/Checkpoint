using System.IO;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Checkpoint;

public sealed class Tray : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private readonly Forms.NotifyIcon _icon = new() { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!), Text = "Checkpoint", Visible = true };
    private static Forms.NotifyIcon? _instance;
    private static Action? _balloonClick;

    // Windows bildirim alanındaki balon bildirimi.
    public static void ShowBalloon(string title, string text, Action? click, int ms = 5000)
    {
        _balloonClick = click;
        _instance?.ShowBalloonTip(Math.Clamp(ms, 1000, 60000), title, text, Forms.ToolTipIcon.Info);
    }

    private readonly Func<IEnumerable<Game>> _games;
    private readonly Action<Game> _play;
    private readonly Action _settings;

    public Tray(Action open, Action exit, Func<IEnumerable<Game>> games, Action<Game> play, Action settings)
    {
        _games = games; _play = play; _settings = settings;
        _instance = _icon;
        _icon.BalloonTipClicked += (_, _) => { var click = _balloonClick; _balloonClick = null; click?.Invoke(); };
        // Menü ölçeği: daha büyük yazı, simge ve satır aralığı.
        var menu = new Forms.ContextMenuStrip
        {
            BackColor = System.Drawing.Color.FromArgb(23, 26, 33), ForeColor = System.Drawing.Color.FromArgb(236, 237, 241),
            Renderer = new TrayRenderer(),
            Font = new System.Drawing.Font("Segoe UI", 11f),
            ImageScalingSize = new System.Drawing.Size(20, 20),
        };
        void RebuildMenu()
        {
            // Menü kapalıyken yenile: NotifyIcon ilk açılışta gerçek menü yüksekliğini bilsin.
            foreach (var old in menu.Items.Cast<Forms.ToolStripItem>().ToArray())
            {
                if (old is Forms.ToolStripMenuItem oldMenuItem) oldMenuItem.Image?.Dispose();
                old.Dispose();
            }
            menu.Items.Clear();
            foreach (var g in _games().ToList()) menu.Items.Add(GameItem(g));
            if (menu.Items.Count > 0) menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(L.I["Settings"], null, (_, _) => _settings());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(L.I["Exit"], null, (_, _) => exit());
        }

        // İlk sağ tıklamadan önce menüyü tam içerikle ve doğru boyutla hazırla.
        RebuildMenu();
        // Oyun listesi güncelse, bir sonraki açılış için menü kapandıktan sonra yenile.
        menu.Closed += (_, _) => RebuildMenu();
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => open();
    }

    private Forms.ToolStripMenuItem GameItem(Game g)
    {
        // '&' menüde kısayol işareti sayılır: oyun adında çift yazılır.
        var item = new Forms.ToolStripMenuItem(g.Name.Replace("&", "&&"));
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(g.ExePath);
            if (icon != null)
            {
                using var source = icon.ToBitmap();
                item.Image = new System.Drawing.Bitmap(source, 20, 20);
            }
        }
        // Simge alınamazsa oyun simgesiz görünür.
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception) { }
        item.Click += (_, _) => _play(g);
        return item;
    }

    public static bool AutoStart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return (k?.GetValue("Checkpoint") ?? k?.GetValue("Kupa")) != null && !DisabledByWindows();
        }
        set
        {
            if (value)
            {
                RegisterAutoStart();
                // Görev Yöneticisi'nden kapatıldıysa o engel de kaldırılır.
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
                approved?.DeleteValue("Checkpoint", false);
            }
            else
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                k.DeleteValue("Checkpoint", false);
                k.DeleteValue("Kupa", false);
            }
        }
    }

    private static string StartCommand => $"\"{Environment.ProcessPath}\" --tray";

    public static void RegisterAutoStart()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        k.SetValue("Checkpoint", StartCommand);
        k.DeleteValue("Kupa", false);
    }

    // Kayıt exe'nin tam yolunu tutar. Program taşınır, yeni klasörde derlenir ya da kurulum yapılırsa
    // eski yol kalır; bu yüzden her açılışta çalışan exe'ye güncellenir.
    public static void RepairAutoStart()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            var current = k?.GetValue("Checkpoint") as string;
            if (current == null && k?.GetValue("Kupa") == null) return; // başlangıçta açma kapalı
            if (string.Equals(current, StartCommand, StringComparison.OrdinalIgnoreCase)) return;
            RegisterAutoStart();
            Log.Info($"Başlangıç kaydı güncellendi: {current} -> {StartCommand}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error("Başlangıç kaydı güncellenemedi", e);
        }
    }

    // Görev Yöneticisi'nde kapatılan girdi Run anahtarında kalır ama başlatılmaz (ilk bayt tek sayıdır).
    private static bool DisabledByWindows()
    {
        using var k = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return k?.GetValue("Checkpoint") is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
    }

    public void Dispose() { _instance = null; _icon.Visible = false; _icon.Dispose(); }
}

// Tepsi menüsü için koyu temaya uygun renkler.
internal sealed class TrayColors : Forms.ProfessionalColorTable
{
    private static readonly System.Drawing.Color Back = System.Drawing.Color.FromArgb(23, 26, 33);
    private static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(39, 42, 52);
    // Üzerine gelinen satır koyu gri bir kutu alır; yazı hafifçe parlar.
    public static readonly System.Drawing.Color Highlight = Hover;
    public static readonly System.Drawing.Color HighlightText = System.Drawing.Color.White;
    public override System.Drawing.Color ToolStripDropDownBackground => Back;
    public override System.Drawing.Color ImageMarginGradientBegin => Back;
    public override System.Drawing.Color ImageMarginGradientMiddle => Back;
    public override System.Drawing.Color ImageMarginGradientEnd => Back;
    public override System.Drawing.Color MenuBorder => Hover;
    public override System.Drawing.Color MenuItemBorder => Highlight;
    public override System.Drawing.Color MenuItemSelected => Highlight;
    public override System.Drawing.Color MenuItemSelectedGradientBegin => Highlight;
    public override System.Drawing.Color MenuItemSelectedGradientEnd => Highlight;
    public override System.Drawing.Color MenuItemPressedGradientBegin => Highlight;
    public override System.Drawing.Color MenuItemPressedGradientEnd => Highlight;
    public override System.Drawing.Color SeparatorDark => Hover;
    public override System.Drawing.Color SeparatorLight => Hover;
}

// Soldaki simge şeridi ve kenarlık dahil her yeri koyu çizer.
internal sealed class TrayRenderer : Forms.ToolStripProfessionalRenderer
{
    private static readonly System.Drawing.Color Border = System.Drawing.Color.FromArgb(39, 42, 52);

    public TrayRenderer() : base(new TrayColors()) { RoundedEdges = false; }

    protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is Forms.ToolStripDropDownMenu)
        {
            using var pen = new System.Drawing.Pen(Border);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        else base.OnRenderToolStripBorder(e);
    }

    // Üzerine gelinen satır koyu gri boyanır.
    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        if (e.Item is Forms.ToolStripMenuItem && (e.Item.Selected || e.Item.Pressed))
        {
            using var brush = new System.Drawing.SolidBrush(TrayColors.Highlight);
            e.Graphics.FillRectangle(brush, new System.Drawing.Rectangle(0, 0, e.Item.Width, e.Item.Height));
            return;
        }
        base.OnRenderMenuItemBackground(e);
    }

    // Seçili satırın yazısı biraz daha parlak çizilir.
    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item is Forms.ToolStripMenuItem item && (item.Selected || item.Pressed)) e.TextColor = TrayColors.HighlightText;
        base.OnRenderItemText(e);
    }
}
