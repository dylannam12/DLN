using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DLN.Core;

/// <summary>
/// Hook de mouse de bajo nivel. Solo anota si el botón izquierdo FÍSICO está apretado;
/// los movimientos pasan de largo sin ningún trabajo, para no agregar lag.
/// </summary>
internal static unsafe class MouseHook
{
    /// <summary>Marca visible de los eventos que genera DLN ("DLN" en hexadecimal).</summary>
    public const nuint OwnTag = 0x444C4E;
#if DLN_TEST
    /// <summary>Solo en el programa de pruebas: un evento simulado que se trata como si fuera el dedo.</summary>
    public const nuint TestFingerTag = 0x54455354;
    /// <summary>Clics y movimientos del mouse de verdad durante la prueba: pueden alterar el resultado.</summary>
    public static int RealTouches;
#endif

    private const int RingSize = 256;
    private static readonly long[] Ring = new long[RingSize];
    private static long _ringCount, _ringFrom;

    private static volatile bool _down;
    private static long _pressId, _pressTime, _ownSeen;
    private static readonly AutoResetEvent SignalEvent = new(false);

    private static Thread? _thread;
    private static uint _threadId;
    private static nint _hook;

    public static bool Down => _down;
    public static long PressId => Volatile.Read(ref _pressId);
    public static long PressTime => Volatile.Read(ref _pressTime);
    /// <summary>Cuántos clics propios pasaron por el hook; sirve para saber que sigue vivo.</summary>
    public static long OwnSeen => Volatile.Read(ref _ownSeen);
    public static AutoResetEvent Signal => SignalEvent;

    public static bool Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            Native.MSG msg;
            Native.PeekMessageW(&msg, 0, 0, 0, 0); // crea la cola de mensajes
            _threadId = Native.GetCurrentThreadId();
            Install();
            ready.Set();
            while (Native.GetMessageW(&msg, 0, 0, 0) > 0)
                if (msg.message == Native.WM_APP) { Uninstall(); Install(); }
            Uninstall();
        })
        { IsBackground = true, Name = "DLN hook", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait();
        return _hook != 0;
    }

    public static void Stop()
    {
        if (_thread is null) return;
        Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0);
        _thread.Join(1000);
        _thread = null;
        _down = false;
    }

    /// <summary>Windows puede quitar un hook sin avisar. Esto lo vuelve a poner.</summary>
    public static void Reinstall()
    {
        _down = false;
        Native.PostThreadMessageW(_threadId, Native.WM_APP, 0, 0);
    }

    private static void Install() =>
        _hook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, &Callback, Native.GetModuleHandleW(null), 0);

    private static void Uninstall()
    {
        if (_hook != 0) Native.UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    [UnmanagedCallersOnly]
    private static nint Callback(int code, nint wParam, nint lParam)
    {
#if DLN_TEST
        if (code >= 0 && (((Native.MSLLHOOKSTRUCT*)lParam)->flags & Native.LLMHF_INJECTED) == 0) Interlocked.Increment(ref RealTouches);
#endif
        if (code >= 0 && (wParam == Native.WM_LBUTTONDOWN || wParam == Native.WM_LBUTTONUP))
        {
            var e = (Native.MSLLHOOKSTRUCT*)lParam;
            bool isDown = wParam == Native.WM_LBUTTONDOWN;
            bool physical = (e->flags & Native.LLMHF_INJECTED) == 0;
#if DLN_TEST
            physical |= e->dwExtraInfo == TestFingerTag;
#endif
            if (physical)
            {
                if (isDown)
                {
                    long t = Stopwatch.GetTimestamp();
                    Volatile.Write(ref _pressTime, t);
                    Interlocked.Increment(ref _pressId);
                    Record(t);
                }
                _down = isDown;
                SignalEvent.Set();
            }
            else if (isDown && e->dwExtraInfo == OwnTag)
            {
                Interlocked.Increment(ref _ownSeen);
                Record(Stopwatch.GetTimestamp());
            }
        }
        return Native.CallNextHookEx(0, code, wParam, lParam);
    }

    private static void Record(long t)
    {
        long n = _ringCount;
        Volatile.Write(ref Ring[n & (RingSize - 1)], t);
        Volatile.Write(ref _ringCount, n + 1);
    }

    /// <summary>Empieza a contar de cero, para no promediar los clics de dos modos.</summary>
    public static void RestartMeter() => Volatile.Write(ref _ringFrom, Volatile.Read(ref _ringCount));

    /// <summary>CPS reales medidos en el último segundo (clics que de verdad pasaron por Windows).</summary>
    public static double MeasureCps()
    {
        long now = Stopwatch.GetTimestamp(), count = Volatile.Read(ref _ringCount), from = Volatile.Read(ref _ringFrom);
        if (count <= from) return 0;
        long newest = Volatile.Read(ref Ring[(count - 1) & (RingSize - 1)]);
        if (now - newest > Stopwatch.Frequency * 3 / 10) return 0;
        long oldest = newest;
        int n = 1;
        for (long i = count - 2; i >= from && n < RingSize / 2; i--)
        {
            long t = Volatile.Read(ref Ring[i & (RingSize - 1)]);
            if (newest - t > Stopwatch.Frequency) break;
            oldest = t;
            n++;
        }
        return n < 3 ? n : (n - 1) * (double)Stopwatch.Frequency / (newest - oldest);
    }
}
