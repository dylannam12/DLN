using System.Diagnostics;

namespace DLN.Core;

/// <summary>
/// Auto refill: abre el inventario, pasa el ítem elegido a los lugares vacíos de la barra y lo cierra.
/// Mira la ventana del juego como una foto y usa el teclado y el mouse; no toca el juego por dentro.
/// </summary>
internal sealed unsafe class Refiller(Session session)
{
    private const nuint Tag = 0x444C52;
    private const int Shift = 0x10, ClickEveryMs = 50; // el juego lee los clics 20 veces por segundo
    /// <summary>Con pocos FPS el juego tarda en leer el teclado: la tecla dura más y se repite si no pasó nada.</summary>
    internal const int HoldMs = 70, OpenTries = 3, OpenWaitMs = 800, StuckMs = 3000;
    private int _busy;
    private volatile bool _quit, _learning;

    /// <summary>Esperando que muestres el ítem en el juego.</summary>
    public bool Learning { get => _learning; set => _learning = value; }
    /// <summary>Terminó: mensaje para mostrar y si salió bien.</summary>
    public event Action<string, bool>? Finished;
    public event Action<uint[]>? Learned;
    /// <summary>No hizo nada, y por qué. Va sin sonido: también pasa al escribir en el chat.</summary>
    public event Action<string>? Skipped;

    /// <summary>Tocaste la tecla. Vuelve enseguida; el trabajo sigue en otro hilo.</summary>
    public void Trigger()
    {
        nint game = session.Target;
        if (game == 0) { Skipped?.Invoke("No encuentro Minecraft abierto."); return; }
        if (Native.GetForegroundWindow() != game) { Skipped?.Invoke("Minecraft no estaba al frente."); return; }
        // Funciona con el clicker prendido o apagado; la emergencia lo corta hasta volver a encender.
        if (!_learning && session.Emergency) { Skipped?.Invoke("Está detenido todo. Encendé DLN para volver a usarlo."); return; }
        if (!_learning && !session.Settings.AutoRefill) { Skipped?.Invoke("El auto refill está apagado."); return; }
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;
        new Thread(() =>
        {
            try
            {
                using var cursor = new CursorProbe();
                // Con el inventario cerrado no hay nada que mostrar: la tecla vuelve a hacer el refill de siempre
                if (_learning && cursor.IsVisible()) { Learn(game, cursor); return; }
                _learning = false;
                if (!session.Emergency && session.Settings.AutoRefill) Refill(game, cursor);
                else Finished?.Invoke("El auto refill está apagado.", false);
            }
            finally { Volatile.Write(ref _busy, 0); }
        })
        { IsBackground = true, Name = "DLN refill", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>Al cerrar DLN: corta y espera a que suelte las teclas.</summary>
    public void Stop()
    {
        _quit = true;
        for (int i = 0; i < 100 && Volatile.Read(ref _busy) != 0; i++) Thread.Sleep(10);
    }

    private bool Ok(nint game) => !_quit && !session.Emergency && session.Target == game && Native.GetForegroundWindow() == game;

    private string Stopped(nint game) => session.Emergency ? "Se cortó: tocaste Detener todo."
        : Native.GetForegroundWindow() != game ? "Se cortó: Minecraft dejó de estar al frente." : "Se cortó antes de terminar.";

    private void Learn(nint game, CursorProbe cursor)
    {
        Native.POINT p;
        if (!cursor.IsVisible() || !Native.GetCursorPos(&p)) { Finished?.Invoke("Primero abrí el inventario.", false); return; }
        var local = p;
        Native.ScreenToClient(game, &local);
        MoveAside(game); // el juego aclara el lugar que está debajo del mouse
        Thread.Sleep(120);
        var frame = ScreenShot.Take(game);
        MoveTo(p.X, p.Y);
        var grid = frame is null ? null : InventoryVision.FindGrid(frame);
        if (grid is null) { Finished?.Invoke("No encuentro el inventario en la pantalla.", false); return; }
        int slot = grid.Hit(local.X, local.Y);
        var item = slot < 0 ? null : InventoryVision.Read(frame!, grid, slot);
        if (item is null || InventoryVision.IsEmpty(item)) { Finished?.Invoke("Poné el mouse justo sobre el ítem.", false); return; }
        if (!InventoryVision.HasPlainBackground(item)) { Finished?.Invoke("El fondo tapa el ítem. Elegilo en un mundo en creativo.", false); return; }
        _learning = false;
        Learned?.Invoke(item);
        Finished?.Invoke("Ítem guardado.", true);
    }

    private void Refill(nint game, CursorProbe cursor)
    {
        var item = InventoryVision.Unpack(session.Settings.OtherItem) ?? PackItem.Current()?.Pixels;
        if (item is null) { Finished?.Invoke("No pude leer la poción de tu resource pack. Elegila en el juego.", false); return; }
        bool alreadyOpen = cursor.IsVisible();
        if (alreadyOpen && !InventoryWatch.Open) { Skipped?.Invoke("Había otra cosa abierta: el chat, un menú o un cofre."); return; }
        int key = session.Settings.Keys[(int)HotkeyAction.Inventory];
        if (key <= 6 && !alreadyOpen) { Finished?.Invoke("La tecla de inventario tiene que ser del teclado.", false); return; }

        bool opened = false, shift = false;
        string message = "";
        int moved = 0, slowness = 0;
        ClickEngine.Suspended = true;
        try
        {
            if (!alreadyOpen)
            {
                opened = true;
                var clock = Stopwatch.StartNew();
                if (!Open(() => Tap(key), cursor.IsVisible, () => Ok(game), () => CaughtUp(game)))
                {
                    message = Ok(game) ? "El inventario no se abrió: Minecraft no respondió a la tecla." : Stopped(game);
                    Wait(1000, () => cursor.IsVisible() || !Ok(game)); // si aparece tarde, abajo se cierra
                    return;
                }
                slowness = (int)clock.ElapsedMilliseconds;
            }
            MoveAside(game);
            Frame? frame = null;
            SlotGrid? grid = null;
            int[] sources = [];
            int bar = 0;
            void Look()
            {
                grid = (frame = ScreenShot.Take(game)) is null ? null : InventoryVision.Locate(frame, item);
                bool[] same = grid is null ? [] : [.. Enumerable.Range(0, SlotGrid.Total).Select(i => InventoryVision.Same(item, InventoryVision.Read(frame!, grid, i)))];
                sources = [.. Enumerable.Range(0, same.Length).Where(i => i < SlotGrid.Main && same[i])];
                bar = same.Skip(SlotGrid.Main).Count(x => x);
            }
            Thread.Sleep(30);
            // Si tardó en abrirse, también tarda en dibujarse
            Wait(Math.Clamp(slowness * 2, 400, 1200), () => { if (!Ok(game)) return true; Look(); return sources.Length > 0; });
            if (!Ok(game)) { message = Stopped(game); return; }
            if (grid is null) { message = "No encuentro el inventario ni el ítem en la pantalla."; return; }
            if (sources.Length == 0) { message = "No queda ese ítem en el inventario."; return; }
            if (bar == 9) { message = "La barra ya está llena."; return; }

            // No hace falta saber qué huecos hay: con la barra llena, el juego no mueve nada.
            var todo = sources.Take(9 - bar).ToArray();
            for (int pass = 0; pass < 2 && todo.Length > 0 && Ok(game); pass++)
            {
                Key(Shift, true);
                shift = true;
                Thread.Sleep(ClickEveryMs);
                foreach (int slot in todo)
                {
                    // Si el inventario se cerró, el clic iría al mundo
                    if (!Ok(game) || !cursor.IsVisible()) break;
                    var (x, y) = grid.Center(slot);
                    ClickAt(game, x, y);
                    Thread.Sleep(ClickEveryMs);
                }
                Thread.Sleep(20);
                Key(Shift, false);
                shift = false;
                if (!Ok(game)) break;
                if (!cursor.IsVisible()) { message = "El inventario se cerró antes de terminar."; break; }
                MoveAside(game);
                Thread.Sleep(Math.Clamp(slowness, 100, 400));
                // Se mira de nuevo: cuenta lo que de verdad se movió
                if ((frame = ScreenShot.Take(game)) is null) break;
                var gone = todo.Select(i => !InventoryVision.Same(item, InventoryVision.Read(frame, grid, i))).ToArray();
                moved += gone.Count(x => x);
                // Repite los clics que se perdieron en el medio. Los del final quedaron porque no hay más huecos.
                int last = Array.LastIndexOf(gone, true);
                todo = last < 0 ? [todo[0]] : [.. todo.Take(last).Where((_, i) => !gone[i])];
            }
            if (moved > 0) message = moved == 1 ? "Pasó 1 ítem a la barra." : $"Pasó {moved} ítems a la barra.";
            else if (message.Length == 0) message = !Ok(game) ? Stopped(game) : "No se movió nada: la barra no tiene huecos.";
        }
        finally
        {
            if (shift) Key(Shift, false);
            // Solo cierra lo que abrió, y solo si sigue abierto y el juego está al frente
            if (opened && Native.GetForegroundWindow() == game && cursor.IsVisible())
            {
                if (!Close(() => Tap(key), cursor.IsVisible, () => Native.GetForegroundWindow() == game, () => CaughtUp(game)))
                    message += " El inventario quedó abierto.";
            }
            ClickEngine.Suspended = false;
            if (message.Length > 0) Finished?.Invoke(message, moved > 0);
        }
    }

    internal static bool Open(Action press, Func<bool> visible, Func<bool> ok, Func<bool> caughtUp) => Toggle(true, OpenTries, press, visible, ok, caughtUp);
    internal static bool Close(Action press, Func<bool> visible, Func<bool> ok, Func<bool> caughtUp) => Toggle(false, 2, press, visible, ok, caughtUp);

    /// <summary>
    /// La misma tecla abre y cierra: repetirla antes de tiempo deshace lo anterior. Por eso solo se repite
    /// cuando el juego ya atendió el toque y aun así no cambió nada, o sea, cuando el toque se perdió.
    /// </summary>
    private static bool Toggle(bool open, int tries, Action press, Func<bool> visible, Func<bool> ok, Func<bool> caughtUp)
    {
        for (int i = 0; i < tries; i++)
        {
            if (!ok()) return false;
            if (visible() == open) return true;
            press();
            var clock = Stopwatch.StartNew();
            if (Wait(OpenWaitMs, () => visible() == open || !ok())) return ok();
            while (!caughtUp())
            {
                if (visible() == open) return true;
                if (!ok() || clock.ElapsedMilliseconds > StuckMs) return false;
            }
            if (Wait(100, () => visible() == open)) return true;
        }
        return false;
    }

    /// <summary>
    /// Si la ventana ya atendió todo lo que se le mandó. Es un mensaje vacío, como el que usa Windows para saber
    /// si un programa responde. Contesta una vez por cuadro: a la tercera ya pasó un cuadro entero desde la tecla.
    /// </summary>
    internal static bool CaughtUp(nint window)
    {
        for (int i = 0; i < 3; i++)
        {
            const uint nothing = 0, abortIfHung = 2;
            if (Native.SendMessageTimeoutW(window, nothing, 0, 0, abortIfHung, 1000, out _) == 0) { Thread.Sleep(20); return false; }
            Thread.Sleep(20);
        }
        return true;
    }

    private static bool Wait(int ms, Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (done()) return true;
            Thread.Sleep(5);
        }
        return false;
    }

    // ---------- Teclado y mouse ----------

    private static void Tap(int vk)
    {
        Key(vk, true);
        Thread.Sleep(HoldMs);
        Key(vk, false);
    }

    private static void Key(int vk, bool down)
    {
        var i = new Native.KEYINPUT
        {
            type = 1, vk = (ushort)vk, scan = (ushort)Native.MapVirtualKeyW((uint)vk, 0), flags = down ? 0u : 2u, extra = Tag
        };
        Native.SendInput(1, (Native.INPUT*)&i, sizeof(Native.INPUT));
    }

    private static Native.INPUT Mouse(int x, int y, uint flags)
    {
        // Coordenadas de 0 a 65535 sobre todas las pantallas juntas
        int left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), w = Native.GetSystemMetrics(78), h = Native.GetSystemMetrics(79);
        return new Native.INPUT
        {
            mi = new Native.MOUSEINPUT
            {
                dx = (int)(((long)(x - left) * 65536 + w / 2) / w), dy = (int)(((long)(y - top) * 65536 + h / 2) / h),
                dwFlags = flags | Native.MOUSEEVENTF_MOVE | 0xC000, dwExtraInfo = Tag
            }
        };
    }

    private static void MoveTo(int x, int y)
    {
        var i = Mouse(x, y, 0);
        Native.SendInput(1, &i, sizeof(Native.INPUT));
    }

    private static void MoveAside(nint game)
    {
        int* r = stackalloc int[4];
        Native.GetClientRect(game, r);
        var p = new Native.POINT { X = 12, Y = r[3] / 2 };
        Native.ClientToScreen(game, &p);
        MoveTo(p.X, p.Y);
    }

    /// <summary>Mueve y hace clic en un solo envío: si movés el mouse, no se corre el clic.</summary>
    private static void ClickAt(nint game, int x, int y)
    {
        var p = new Native.POINT { X = x, Y = y };
        Native.ClientToScreen(game, &p);
        Native.INPUT* i = stackalloc Native.INPUT[3];
        i[0] = Mouse(p.X, p.Y, 0);
        i[1] = Mouse(p.X, p.Y, Native.MOUSEEVENTF_LEFTDOWN);
        i[2] = Mouse(p.X, p.Y, Native.MOUSEEVENTF_LEFTUP);
        Native.SendInput(3, i, sizeof(Native.INPUT));
    }
}

/// <summary>Foto de la ventana del juego, y nada más que de esa ventana. No se guarda ni sale de la PC.</summary>
internal static unsafe class ScreenShot
{
    public static Frame? Take(nint window)
    {
        int* r = stackalloc int[4];
        if (!Native.GetClientRect(window, r) || r[2] < 320 || r[3] < 240) return null;
        int w = r[2], h = r[3];
        nint dc = Native.CreateCompatibleDC(0);
        var info = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Native.BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32
        };
        nint bmp = Native.CreateDIBSection(dc, &info, 0, out nint bits, 0, 0);
        if (bmp == 0) { Native.DeleteDC(dc); return null; }
        nint old = Native.SelectObject(dc, bmp);
        try
        {
            const uint clientOnly = 1, fullContent = 2;
            bool ok = Native.PrintWindow(window, dc, clientOnly | fullContent);
            Native.GdiFlush();
            return ok ? new Frame(w, h, new Span<uint>((void*)bits, w * h).ToArray()) : null;
        }
        finally
        {
            Native.SelectObject(dc, old);
            Native.DeleteObject(bmp);
            Native.DeleteDC(dc);
        }
    }
}
