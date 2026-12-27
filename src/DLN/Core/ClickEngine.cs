using System.Diagnostics;

namespace DLN.Core;

internal enum EngineStatus { Idle, Clicking, CursorVisible }

/// <summary>Valores que usa el motor. Se reemplaza entero en cada cambio, nunca a medias.</summary>
internal sealed record EngineConfig
{
    public bool Enabled { get; init; }
    public bool Paused { get; init; }
    public double MinCps { get; init; } = 20;
    public double MaxCps { get; init; } = 22;
    /// <summary>En normal no se permite que dos clics queden más juntos que el máximo.</summary>
    public bool StrictCap { get; init; } = true;
    public Rhythm Rhythm { get; init; }
    public nint Target { get; init; }
    /// <summary>Hacer clic también con el inventario abierto.</summary>
    public bool Refill { get; init; }
    public bool Jitter { get; init; }
    public double JitterX { get; init; }
    public double JitterY { get; init; }
}

/// <summary>Hilo que hace los clics mientras el botón físico está apretado.</summary>
internal sealed unsafe class ClickEngine : IDisposable
{
    private static readonly long Freq = Stopwatch.Frequency;
    private static readonly long GuardEvery = Freq / 66;   // foco y cursor: cada 15 ms como mucho
    private static readonly long JitterEvery = Freq / 125; // jitter: cada 8 ms
    private const double DownShare = 0.5;
#if DLN_TEST
    /// <summary>Solo en pruebas: simula que la PC se traba esta cantidad de milisegundos.</summary>
    public static int TestStallMs;
#endif

    private readonly Random _rng = new();
    private readonly Pace _pace;
    private readonly Jitter _jitter;
    private readonly Thread _thread;
    private volatile EngineConfig _cfg = new();
    private volatile bool _quit;
    private volatile EngineStatus _status;
    private bool _strict = true;
    private long _sent, _sentAtSeen, _seen, _seenTime;

    public EngineStatus Status => _status;
    /// <summary>Mientras el refill usa el mouse, el clicker espera.</summary>
    public static volatile bool Suspended;
    /// <summary>Se llama en cada clic (para el sonido). Tiene que ser inmediato.</summary>
    public Action? Clicked;
    /// <summary>Se llama cuando el botón vuelve a subir.</summary>
    public Action? Released;

    public ClickEngine()
    {
        _pace = new Pace(_rng);
        _jitter = new Jitter(_rng);
        _thread = new Thread(Run) { IsBackground = true, Name = "DLN clics", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    public void Configure(EngineConfig cfg)
    {
        _cfg = cfg;
        InventoryWatch.SetTarget(cfg.Target);
        MouseHook.Signal.Set();
    }

    public void Dispose()
    {
        _quit = true;
        MouseHook.Signal.Set();
        _thread.Join(1000);
    }

    private void Run()
    {
        using var timer = new PreciseTimer(MouseHook.Signal);
        using var cursor = new CursorProbe();
        long handled = MouseHook.PressId;
        while (!_quit)
        {
            long id = MouseHook.PressId;
            if (!MouseHook.Down || id == handled)
            {
                MouseHook.Signal.WaitOne(); // sin apretar nada, el hilo duerme: 0 % de CPU
                continue;
            }
            handled = id;
            Hold(id, timer, cursor);
            _status = EngineStatus.Idle;
        }
    }

    private static bool Held(long id) => MouseHook.Down && MouseHook.PressId == id;

    /// <summary>Todo lo que pasa desde que apretás el botón hasta que lo soltás.</summary>
    private void Hold(long id, PreciseTimer timer, CursorProbe cursor)
    {
        // Solo cuenta si apretaste dentro del juego.
        nint target = _cfg.Target;
        if (target == 0 || Native.GetForegroundWindow() != target) return;
        bool startedInMenu = !Suspended && cursor.IsVisible(), refilled = false;
        if (startedInMenu && !_cfg.Refill) return;

        bool up = false, running = false;
        long nextUp = 0, nextDown = 0, nextJitter = 0, lastDown = 0;
        ResetWatchdog();

        while (!_quit && Held(id))
        {
            var cfg = _cfg;
#if DLN_TEST
            if (Interlocked.Exchange(ref TestStallMs, 0) is > 0 and var stall) Thread.Sleep(stall);
#endif
            // Al cambiar de ventana se corta: hay que volver a apretar para seguir.
            if (cfg.Target != target || Native.GetForegroundWindow() != target) return;

            if (Suspended)
            {
                if (!up) { Button(false); up = true; }
                running = false;
                _status = EngineStatus.Idle;
                timer.WaitUntil(Stopwatch.GetTimestamp() + GuardEvery);
                continue;
            }

            bool visible = cursor.IsVisible();
            // Un clic en "Volver al juego" no debe arrancar los clics; después de refilear, sí se sigue de largo.
            if (startedInMenu && !visible && !refilled) return;
            bool refill = visible && cfg.Refill && InventoryWatch.Open && OverGame(target)
                // Un toque dentro del inventario es un clic común, para poder ordenar los ítems.
                && (!startedInMenu || refilled || ShiftDown() || Stopwatch.GetTimestamp() - MouseHook.PressTime > Freq / 5);
            if (!cfg.Enabled || cfg.Paused || (visible && !refill))
            {
                // Si pausaste para picar, se vuelve a apretar el botón que seguís teniendo apretado.
                if (up && !visible) { Button(true); up = false; if (!MouseHook.Down) { Button(false); return; } }
                if (!visible) JitterHome();
                running = false;
                _status = visible && cfg.Enabled && !cfg.Paused ? EngineStatus.CursorVisible : EngineStatus.Idle;
                timer.WaitUntil(Stopwatch.GetTimestamp() + GuardEvery);
                continue;
            }

            long now = Stopwatch.GetTimestamp();
            if (!running)
            {
                // El primer clic es el tuyo; los demás se cuentan desde ese instante.
                running = true;
                long first = MouseHook.PressTime;
                if (now - first > Freq / 50) first = now;
                else Clicked?.Invoke();
                long p = Period(cfg, now);
                lastDown = first;
                nextDown = first + p;
                nextUp = first + (long)(p * DownShare);
                nextJitter = now;
                ResetWatchdog();
                _status = EngineStatus.Clicking;
            }

            if (cfg.StrictCap != _strict)
            {
                // Cambió entre normal y blatant: se olvida lo que había programado el otro modo.
                _strict = cfg.StrictCap;
                long p = Period(cfg, now);
                nextDown = Math.Max(now, lastDown + p);
                nextUp = lastDown + (long)(p * DownShare);
                MouseHook.RestartMeter();
            }

            if (!HookAlive(now))
            {
                // Windows quitó el hook: no sabríamos cuándo soltás, así que se detiene.
                Button(false);
                MouseHook.Reinstall();
                return;
            }

            bool jitter = cfg.Jitter && !visible;
            if (jitter)
            {
                if (now >= nextJitter)
                {
                    var (dx, dy) = _jitter.Step(now / (double)Freq, cfg.JitterX, cfg.JitterY);
                    Move(dx, dy);
                    nextJitter = now + JitterEvery;
                }
            }
            else if (!visible) JitterHome();

            if (!up && now >= nextUp)
            {
                Button(false);
                up = true;
                Released?.Invoke();
            }
            else if (up && now >= nextDown)
            {
                if (!Held(id)) break;
                Button(true);
                up = false;
                lastDown = now;
                refilled |= refill;
                // Si soltaste justo en este instante, se corrige enseguida: nunca queda pegado.
                if (!MouseHook.Down) { Button(false); break; }
                Clicked?.Invoke();

                long p = Period(cfg, now);
                long late = now - nextDown;
                long tightest = (long)(Freq / cfg.MaxCps * (cfg.StrictCap ? 1.0 : 0.97));
                // Un atraso chico se compensa sin pasar el tope; uno grande se olvida (sin ráfaga).
                long next = late > p / 2 ? now + p : Math.Max(nextDown + p, now + tightest);
                nextDown = next;
                nextUp = now + (long)((next - now) * DownShare);
            }

            long wake = Math.Min(up ? nextDown : nextUp, now + GuardEvery);
            if (jitter) wake = Math.Min(wake, nextJitter);
            timer.WaitUntil(wake);
        }

        if (running && !up) Released?.Invoke();
        if (!MouseHook.Down && Native.GetForegroundWindow() == target && !cursor.IsVisible()) JitterHome();
    }

    private static bool ShiftDown() => Native.GetAsyncKeyState(0x10) < 0;

    /// <summary>El cursor está sobre el juego, no sobre la barra de título ni la X.</summary>
    private static bool OverGame(nint target)
    {
        Native.POINT p;
        int* r = stackalloc int[4];
        if (!Native.GetCursorPos(&p) || Native.GetAncestor(Native.WindowFromPoint(p), 2) != target) return false;
        return Native.ScreenToClient(target, &p) && Native.GetClientRect(target, r) && p.X >= 0 && p.Y >= 0 && p.X < r[2] && p.Y < r[3];
    }

    private long Period(EngineConfig cfg, long now) =>
        (long)(Freq / _pace.Cps(cfg.Rhythm, cfg.MinCps, cfg.MaxCps, now / (double)Freq));

    private void ResetWatchdog()
    {
        _seen = MouseHook.OwnSeen;
        _sentAtSeen = _sent;
        _seenTime = Stopwatch.GetTimestamp();
    }

    /// <summary>Los clics propios también pasan por el hook. Si dejan de verse, el hook murió.</summary>
    private bool HookAlive(long now)
    {
        long seen = MouseHook.OwnSeen;
        if (seen != _seen || _sent == _sentAtSeen)
        {
            _seen = seen;
            _sentAtSeen = _sent;
            _seenTime = now;
            return true;
        }
        return now - _seenTime < Freq * 3 / 10;
    }

    private void Button(bool down)
    {
        if (down) _sent++;
        Send(down ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_LEFTUP, 0, 0);
    }

    private void JitterHome()
    {
        if (!_jitter.Displaced) return;
        var (dx, dy) = _jitter.Home();
        Move(dx, dy);
    }

    private static void Move(int dx, int dy)
    {
        if (dx != 0 || dy != 0) Send(Native.MOUSEEVENTF_MOVE, dx, dy);
    }

    private static void Send(uint flags, int dx, int dy)
    {
        var i = new Native.INPUT
        {
            type = 0,
            mi = new Native.MOUSEINPUT { dx = dx, dy = dy, dwFlags = flags, dwExtraInfo = MouseHook.OwnTag }
        };
        Native.SendInput(1, &i, sizeof(Native.INPUT));
    }
}
