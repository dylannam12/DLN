namespace DLN.Core;

/// <summary>
/// Sabe si lo que está abierto es el inventario, sin mirar adentro del juego: el cursor aparece
/// justo después de tocar la tecla del inventario. Con el chat (T) o el menú (Esc) no pasa eso.
/// </summary>
internal static class InventoryWatch
{
    // Largo, para un juego lento. No se confunde con el chat: la tecla que cierra no cuenta y cada toque vale una sola vez.
    private const int OpenWithinMs = 2000;
    private static volatile bool _open;
    private static nint _target;
    private static long _keyTime = -OpenWithinMs;
    private static bool _wasVisible = true;

    public static bool Open => _open;
    public static void SetTarget(nint hwnd) => Volatile.Write(ref _target, hwnd);

    /// <summary>Lo llama siempre el mismo hilo, el de las teclas, cada 15 ms.</summary>
    public static void Update(bool keyPressed, CursorProbe cursor)
    {
        nint target = Volatile.Read(ref _target);
        if (target == 0 || Native.GetForegroundWindow() != target) return;
        Update(keyPressed, cursor.IsVisible(), Environment.TickCount64);
    }

    internal static void Update(bool keyPressed, bool visible, long now)
    {
        if (keyPressed && !_wasVisible) _keyTime = now;
        if (!visible) _open = false;
        else if (!_wasVisible)
        {
            _open = now - _keyTime < OpenWithinMs;
            _keyTime = now - OpenWithinMs;
        }
        _wasVisible = visible;
    }
}