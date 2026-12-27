using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Checkpoint;

[Flags]
public enum Pad : ushort { None = 0, Up = 1, Down = 2, Left = 4, Right = 8, Start = 0x10, Back = 0x20, LB = 0x100, RB = 0x200, A = 0x1000, B = 0x2000, Y = 0x8000 }

// XInput olay göndermez: yalnız etkinken ~30 ms'de bir okunur, diğer zamanlarda tamamen durur.
public sealed class Gamepad : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State { public uint Packet; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out State state);

    public static readonly Pad[] Combos = { Pad.Back | Pad.Y, Pad.Back | Pad.Start, Pad.LB | Pad.RB | Pad.Back };

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly Timer _timer;
    private int _slot = -1, _busy;
    private long _nextSearch;
    private Pad _last;
    private bool _active;
    private volatile bool _disposed;

    public event Action<Pad, Pad>? Changed; // (önceki, şimdiki)

    public Gamepad() => _timer = new Timer(_ => Poll());

    public bool Active
    {
        set
        {
            if (_disposed || _active == value) return;
            _active = value;
            _timer.Change(value ? 0 : Timeout.Infinite, value ? 33 : Timeout.Infinite);
        }
    }

    // Sol çubuk yön tuşu sayılır.
    public static Pad Map(ushort buttons, short x, short y) => (Pad)buttons
        | (y > 16000 ? Pad.Up : y < -16000 ? Pad.Down : Pad.None)
        | (x < -16000 ? Pad.Left : x > 16000 ? Pad.Right : Pad.None);

    public static bool Pressed(Pad before, Pad now, Pad combo) => (now & combo) == combo && (before & combo) != combo;

    private void Poll()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            State state = default;
            if (_slot < 0 || XInputGetState((uint)_slot, out state) != 0)
            {
                _slot = -1;
                // Boş yuvaları sorgulamak pahalıdır; arama 2 saniyede bir yapılır.
                if (Environment.TickCount64 >= _nextSearch)
                {
                    _nextSearch = Environment.TickCount64 + 2000;
                    for (uint i = 0; i < 4 && _slot < 0; i++)
                        if (XInputGetState(i, out state) == 0) _slot = (int)i;
                }
                if (_slot < 0) { _last = Pad.None; return; }
            }
            var now = Map(state.Buttons, state.LX, state.LY);
            if (now == _last) return;
            var before = _last;
            _last = now;
            // Kapanan ya da boşaltılmış uygulamada arayüze iş gönderilmez.
            if (!_disposed && !_ui.HasShutdownStarted) _ui.BeginInvoke(() => Changed?.Invoke(before, now));
        }
        catch (DllNotFoundException)
        {
            // XInput yoksa zamanlayıcı durur; Dispose sonrası çağrı hata vermesin.
            try { if (!_disposed) _timer.Change(Timeout.Infinite, Timeout.Infinite); } catch (ObjectDisposedException) { }
        }
        finally { _busy = 0; }
    }

    public void Dispose() { _disposed = true; _active = false; _timer.Dispose(); }
}
