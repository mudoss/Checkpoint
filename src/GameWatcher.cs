using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Checkpoint;

// Öne gelen pencere olayıyla oyunu algılar, süreç kapanma olayıyla süreyi yazar.
public sealed class GameWatcher : IDisposable
{
    private delegate void WinEvent(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEvent cb, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

    private readonly IReadOnlyCollection<Game> _games;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<Game, (Process Process, Stopwatch Time)> _running = new();
    private readonly WinEvent _callback; // çöp toplayıcıdan korunur
    private readonly IntPtr _hook;

    public event Action? Changed;
    public event Action<Game>? Started;
    public event Action<Game, long>? Stopped;
    public Game? Current => _running.Keys.LastOrDefault();

    public GameWatcher(IReadOnlyCollection<Game> games)
    {
        _games = games;
        _callback = (_, _, hwnd, _, _, _, _) => Check(hwnd);
        _hook = SetWinEventHook(3, 3, IntPtr.Zero, _callback, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND
        Check(GetForegroundWindow());
    }

    private static string? PathOf(uint pid)
    {
        var handle = OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var name = new StringBuilder(1024);
            var size = name.Capacity;
            return QueryFullProcessImageName(handle, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    private Game? Match(string path) =>
        _games.FirstOrDefault(g => path.Equals(g.ExePath, StringComparison.OrdinalIgnoreCase))
        ?? _games.FirstOrDefault(g => Path.GetDirectoryName(g.ExePath) is string d && d.Length > 3
            && path.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase));

    // Öndeki pencere izlenen bir oyuna mı ait? Kısayol yalnızca oyun öndeyken yakalanır.
    public bool ForegroundIsGame()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        return pid != 0 && PathOf(pid) is string path && Match(path) != null;
    }

    private void Check(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || PathOf(pid) is not string path) return;
        var game = Match(path);
        if (game == null || _running.ContainsKey(game)) return;
        try
        {
            var process = Process.GetProcessById((int)pid);
            Attach(game, process, Stopwatch.StartNew());
            Changed?.Invoke();
            Started?.Invoke(game);
        }
        // Yönetici olarak çalışan oyunlara erişim reddedilebilir.
        catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException) { }
    }

    private void Attach(Game game, Process process, Stopwatch time)
    {
        process.Exited += (_, _) => _ui.BeginInvoke(() => Exited(game, process));
        process.EnableRaisingEvents = true; // süreç çoktan kapandıysa olay yine tetiklenir
        _running[game] = (process, time);
    }

    // Başlatıcı kapanıp asıl oyun açık kaldıysa süre o süreçle sayılmaya devam eder.
    private void Exited(Game game, Process process)
    {
        if (!_running.TryGetValue(game, out var r) || r.Process != process) return;
        foreach (var other in Process.GetProcesses())
        {
            try
            {
                if (other.Id != process.Id && other.MainWindowHandle != IntPtr.Zero
                    && PathOf((uint)other.Id) is string path && Match(path) == game)
                {
                    Attach(game, other, r.Time);
                    process.Dispose();
                    return;
                }
            }
            catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException) { }
            other.Dispose();
        }
        Stop(game);
    }

    private void Stop(Game game)
    {
        if (!_running.Remove(game, out var r)) return;
        var seconds = (long)r.Time.Elapsed.TotalSeconds;
        game.Seconds += seconds;
        game.LastPlayed = DateTime.Now;
        Stopped?.Invoke(game, seconds);
        r.Process.Dispose();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        UnhookWinEvent(_hook);
        Stopped = null; // kapanırken bildirim açılmaz
        foreach (var g in _running.Keys.ToList()) Stop(g);
    }
}
