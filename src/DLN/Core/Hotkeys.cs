namespace DLN.Core;

internal enum HotkeyAction { Toggle, Pause, Blatant, Emergency, Inventory, Refill }

/// <summary>
/// Mira solo las 6 teclas elegidas, unas 60 veces por segundo. No usa hook de teclado,
/// no le quita las teclas al juego y funciona aunque estés corriendo con Ctrl.
/// </summary>
internal sealed class Hotkeys : IDisposable
{
    private readonly Thread _thread;
    public const int Count = 6;
    private readonly bool[] _was = new bool[Count];
    private volatile int[] _keys = new int[Count];
    private volatile bool _quit;

    /// <summary>Mientras se elige una tecla nueva, no se dispara ninguna.</summary>
    public volatile bool Suspended;
    public event Action<HotkeyAction>? Pressed;
    /// <summary>Se soltó una tecla que estuvo apretada más de lo que dura un toque.</summary>
    public event Action<HotkeyAction>? LongReleased;
    private const int LongPressMs = 350;
    private readonly long[] _since = new long[Count];

    public Hotkeys()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "DLN teclas", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();
    public void SetKeys(int[] virtualKeys) => _keys = (int[])virtualKeys.Clone();

    private void Run()
    {
        using var cursor = new CursorProbe();
        int[]? primed = null;
        while (!_quit)
        {
            var keys = _keys;
            bool quiet = Suspended || !ReferenceEquals(primed, keys);
            bool inventory = false;
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i] == 0) continue;
                short s = Native.GetAsyncKeyState(keys[i]);
                bool down = s < 0;
                if (!quiet && !_was[i] && (down || (s & 1) != 0))
                {
                    _since[i] = Environment.TickCount64;
                    // La del inventario no hace nada en DLN: solo se anota que la tocaste.
                    if (i == (int)HotkeyAction.Inventory) inventory = true;
                    else Pressed?.Invoke((HotkeyAction)i);
                }
                if (!quiet && _was[i] && !down && _since[i] != 0)
                {
                    if (Environment.TickCount64 - _since[i] > LongPressMs) LongReleased?.Invoke((HotkeyAction)i);
                    _since[i] = 0;
                }
                _was[i] = down;
            }
            primed = keys;
            InventoryWatch.Update(inventory, cursor);
            Thread.Sleep(15);
        }
    }

    public void Dispose()
    {
        _quit = true;
        _thread.Join(500);
    }
}
