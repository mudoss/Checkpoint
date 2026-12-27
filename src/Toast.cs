using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Checkpoint;

// Odak çalmayan bildirim penceresi. Tıklama işlevi yoksa tıklamayı alttaki pencereye geçirir.
public sealed class Toast : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);

    private static readonly List<Toast> Open = new();
    private static SoundPlayer? _player;
    private static MemoryStream? _stream;

    private readonly string _key;
    private readonly bool _clickable;

    private Toast(Achievement a, string header, double? percent, double scale, Action? onClick, double? progressCurrent, double? progressMax, string? key = null)
    {
        // Anahtar oyunu da içerir: farklı oyunların aynı kimliği birbirini kaldırmaz.
        _key = key ?? (a.Id.Length > 0 ? header + "|" + a.Id : "");
        _clickable = onClick != null && Settings.Current.ToastClick;
        Foreground = (Brush)Application.Current.Resources["Text"];
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;

        var seconds = (double)Settings.Current.ToastSeconds;
        var view = new SteamToastView(a, percent, scale, seconds, progressCurrent, progressMax);
        Content = view;
        if (_clickable)
        {
            Cursor = Cursors.Hand;
            MouseLeftButtonUp += (_, _) => { Remove(this); onClick?.Invoke(); };
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(h, -20) | 0x80 | 0x08000000;
        if (!_clickable) style |= 0x20;
        SetWindowLong(h, -20, style);
    }

    public static void Show(Achievement a, string header, double? percent = null, Action? onClick = null, double? progressCurrent = null, double? progressMax = null, string? key = null)
    {
        var s = Settings.Current;
        if (s.ToastNative)
        {
            var body = percent is double p ? $"{a.Name} ({p:0}%)"
                : a.DisplayDescription.Length > 0 ? $"{a.Name} — {a.DisplayDescription}" : a.Name;
            if (body.Length > 200) body = body[..200];
            Tray.ShowBalloon(header, body, s.ToastClick ? onClick : null, s.ToastSeconds * 1000);
            return;
        }
        var scale = new[] { 0.85, 1, 1.25 }[Math.Clamp(s.ToastScale, 0, 2)];
        var toast = new Toast(a, header, percent, scale, onClick, progressCurrent, progressMax, key);
        if (toast._key.Length > 0) Open.Where(t => t._key == toast._key).ToList().ForEach(Remove);
        while (Open.Count >= 4) Remove(Open[0]);

        var area = SystemParameters.WorkArea;
        var corner = Math.Clamp(s.ToastCorner, 0, 5);
        var right = corner is 1 or 3;
        var bottom = corner is 2 or 3 or 5;
        var center = corner is 4 or 5;
        Open.Add(toast);

        var seconds = (double)s.ToastSeconds;
        toast.Opacity = 0;
        toast.Show();
        toast.UpdateLayout();
        var w = toast.ActualWidth > 0 ? toast.ActualWidth : 360;
        var h = toast.ActualHeight > 0 ? toast.ActualHeight : 150;
        toast.Left = center ? area.Left + (area.Width - w) / 2 : right ? area.Right - w - 16 : area.Left + 16;
        // Kart yükseklikleri farklı olabilir: yeni kart, açık olanların gerçek sınırının ötesine konur.
        var others = Open.Where(t => t != toast).ToList();
        toast.Top = bottom
            ? (others.Count == 0 ? area.Bottom - 8 : others.Min(t => t.Top) - 8) - h
            : others.Count == 0 ? area.Top + 16 : others.Max(t => t.Top + t.ActualHeight) + 8;
        // Bildirim ekranın solundan/sağından taşmaz.
        toast.Left = Math.Max(area.Left + 8, Math.Min(toast.Left, area.Right - w - 8));

        var fade = new DoubleAnimationUsingKeyFrames();
        foreach (var (value, time) in new[] { (0.0, 0.0), (1.0, 0.15), (1.0, seconds), (0.0, seconds + 0.3) })
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time))));
        fade.Completed += (_, _) => Remove(toast);
        toast.BeginAnimation(OpacityProperty, fade);
    }

    private static void Remove(Toast toast)
    {
        if (Open.Remove(toast)) toast.Close();
    }

    private static readonly Dictionary<string, byte[]?> _builtIn = new();

    private static byte[]? ResourceWav(string name)
    {
        if (_builtIn.TryGetValue(name, out var cached)) return cached;
        try
        {
            var info = Application.GetResourceStream(new Uri($"pack://application:,,,/{name}"));
            if (info == null) { _builtIn[name] = null; return null; }
            using var s = info.Stream;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var data = ms.ToArray();
            _builtIn[name] = data;
            return data;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException)
        {
            Log.Error($"Ses yüklenemedi: {name}", e);
            _builtIn[name] = null;
            return null;
        }
    }

    private static byte[]? DefaultWav() => ResourceWav("xbox.wav");

    private static string? PackWavName(int pack, string? rarity, bool progress)
    {
        if (pack == 1) return "sfx.wav";
        if (pack == 2)
        {
            if (progress) return "cepte2_ilerleme.wav";
            return rarity switch { "bronze" => "cepte2_bronz.wav", "silver" => "cepte2_gumus.wav", _ => "cepte2_altin.wav" };
        }
        return null;
    }

    public static void PlaySound(string? rarity = null, bool progress = false)
    {
        var s = Settings.Current;
        if (!s.Sound || s.SoundVolume <= 0) return;
        var pack = Math.Clamp(s.SoundPack, 0, 3);
        if (pack == 3)
        {
            if (File.Exists(s.SoundFile) && PlayWav(s.SoundFile, s.SoundVolume)) return;
        }
        else if (pack == 1 || pack == 2)
        {
            var name = PackWavName(pack, rarity, progress);
            if (name != null && ResourceWav(name) is byte[] data && PlayWav(data, s.SoundVolume)) return;
        }
        else
        {
            if (DefaultWav() is byte[] d && PlayWav(d, s.SoundVolume)) return;
        }
        if (pack != 3 && File.Exists(s.SoundFile) && PlayWav(s.SoundFile, s.SoundVolume)) return;
        SystemSounds.Asterisk.Play();
    }

    private static bool PlayWav(string path, int volume)
    {
        try { return PlayWav(File.ReadAllBytes(path), volume); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            try { new SoundPlayer(path).Play(); return true; }
            catch (Exception e2) when (e2 is IOException or InvalidOperationException or ArgumentException) { return false; }
        }
    }

    private static bool PlayWav(byte[] data, int volume)
    {
        try
        {
            data = (byte[])data.Clone(); // önbellekteki ses her çalışta yeniden ölçeklenmesin
            if (data.Length > 44 && Encoding.ASCII.GetString(data, 0, 4) == "RIFF" && Encoding.ASCII.GetString(data, 8, 4) == "WAVE")
            {
                int pos = 12, bits = 0, dataStart = -1, dataLen = 0;
                while (pos + 8 <= data.Length)
                {
                    var id = Encoding.ASCII.GetString(data, pos, 4);
                    var size = BitConverter.ToInt32(data, pos + 4);
                    // Bayt sayacı taşmasın: bozuk parça boyu okumayı bozmaz.
                    if (size < 0 || size > data.Length - pos - 8) break;
                    if (id == "fmt " && pos + 24 <= data.Length) bits = BitConverter.ToInt16(data, pos + 22);
                    else if (id == "data") { dataStart = pos + 8; dataLen = Math.Min(size, data.Length - dataStart); break; }
                    pos += 8 + size + (size & 1);
                }
                if (bits == 16 && dataStart >= 0 && dataLen > 0)
                {
                    // Ses dosyaları düşük seviyede olabilir; önce tepeyi %90'a çek, sonra seviyeyi uygula.
                    var peak = 0;
                    for (var i = dataStart; i + 1 < dataStart + dataLen; i += 2)
                        peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(data, i)));
                    var gain = (peak > 0 ? 32767 * 0.9 / peak : 1.0) * volume / 100.0;
                    for (var i = dataStart; i + 1 < dataStart + dataLen; i += 2)
                    {
                        // Yalnız tepeye yakın kısım yumuşakça sınırlanır; atağı düzleştirmez, cızırdatmaz.
                        var x = BitConverter.ToInt16(data, i) * gain / 32767.0;
                        var a = Math.Abs(x);
                        if (a > 0.8) a = 0.8 + 0.1 * Math.Tanh((a - 0.8) / 0.1);
                        var scaled = Math.Clamp((int)Math.Round(32767 * Math.Sign(x) * a), short.MinValue, short.MaxValue);
                        data[i] = (byte)(scaled & 0xFF);
                        data[i + 1] = (byte)((scaled >> 8) & 0xFF);
                    }
                }
            }
            _player?.Stop();
            _stream?.Dispose();
            _stream = new MemoryStream(data);
            _player = new SoundPlayer(_stream);
            _player.Play();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return false; }
    }
}