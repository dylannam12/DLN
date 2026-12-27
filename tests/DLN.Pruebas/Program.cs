using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DLN.Core;

namespace DLN.Pruebas;

/// <summary>
/// Uso: DLN.Pruebas velocidad 22|30|50 [segundos] [steady|steps|wave]  |  seguridad  |  cambios  |  jitter  |  sonido  |  modos  |  vision
/// Mientras corre no hay que tocar el mouse.
/// </summary>
internal static unsafe class Program
{
    private static readonly double Freq = Stopwatch.Frequency;
    private static int _failures;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string mode = args.Length > 0 ? args[0] : "";
        if (mode == "sonido") { SoundTest(); return _failures; }
        if (mode == "refill")
        {
            try { RealRefill(); }
            catch (InvalidOperationException e) { Console.WriteLine("CORTADA: " + e.Message); return 1; }
            return _failures;
        }
        if (mode == "tecla") { PressV(); return _failures; }
        if (mode == "packs") { PacksTest(args.Length > 1 ? args[1] : null); return _failures; }
        if (mode == "abrir") { OpenTest(); return _failures; }
        if (mode == "vision") { VisionTest(args.Length > 1 ? args[1] : null); return _failures; }
        if (mode == "modos") { ModesTest(); return _failures; }
        if (mode == "ventanas")
        {
            foreach (var w in GameWindows.List(false)) Console.WriteLine($"{w}  clase={w.Class}");
            using var probe = new CursorProbe();
            Console.WriteLine($"Cursor visible ahora: {probe.IsVisible()}");
            return 0;
        }
        if (mode == "juego") { RealGame(); return _failures; }
        if (mode == "hijo") { Child((nint)long.Parse(args[1])); return 0; }
        if (mode is not ("velocidad" or "seguridad" or "jitter" or "cambios"))
        {
            Console.WriteLine("Uso: velocidad 22|30|50 [segundos] | seguridad | cambios | jitter | sonido | modos | vision [captura.png] | refill");
            return 2;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var area = new TestWindow("DLN - ventana de prueba (no toques el mouse)", 0);
        var worker = new Thread(() =>
        {
            try
            {
                area.Focus();
                switch (mode)
                {
                    case "velocidad": Speed(area, int.Parse(args[1]), args.Length > 2 ? int.Parse(args[2]) : 60, args.Length > 3 ? Enum.Parse<Rhythm>(args[3], true) : Rhythm.Steady); break;
                    case "jitter": JitterTest(area); break;
                    case "seguridad": Safety(area); break;
                    case "cambios": Switches(area); break;
                }
            }
            catch (Exception e) { Console.WriteLine("ERROR: " + e); _failures++; }
            finally
            {
                Finger(false);
                Key(0x45, 0x12, false);
                ClipCursor(null);
                app.Dispatcher.Invoke(app.Shutdown);
            }
        });
        worker.Start();
        app.Run();
        worker.Join();
        if (MouseHook.RealTouches > 0) Console.WriteLine($"AVISO: se tocó o movió el mouse de verdad {MouseHook.RealTouches} veces durante la prueba.");
        Console.WriteLine(_failures == 0 ? "RESULTADO: OK" : $"RESULTADO: {_failures} FALLAS");
        return _failures;
    }

    private static void Check(string name, bool ok, string detail = "")
    {
        if (!ok) _failures++;
        Console.WriteLine($"[{(ok ? "OK" : "FALLA")}] {name}{(detail.Length > 0 ? "  (" + detail + ")" : "")}");
    }

    // ---------- Velocidad ----------

    private static void Speed(TestWindow area, int cps, int seconds, Rhythm rhythm)
    {
        using var rig = new Rig(area.Handle);
        rig.Sound.Configure(true, 0, 0, ""); // todo el camino del audio, en silencio
        bool normal = cps <= 22;
        rig.Session.Settings.Rhythm = rhythm;
        rig.Session.Settings.BlatantCps = normal ? 30 : cps;
        rig.Session.Do(HotkeyAction.Toggle);
        if (!normal) rig.Session.Do(HotkeyAction.Blatant);
        Thread.Sleep(300);

        using var me = Process.GetCurrentProcess();
        area.Clear();
        var cpu = me.TotalProcessorTime;
        long t0 = Stopwatch.GetTimestamp();
        Finger(true);
        Thread.Sleep(seconds * 1000);
        double shown = MouseHook.MeasureCps();
        Finger(false);
        double wall = (Stopwatch.GetTimestamp() - t0) / Freq;
        me.Refresh();
        double cpuShare = (me.TotalProcessorTime - cpu).TotalSeconds / wall * 100;
        Thread.Sleep(300);

        var d = area.Downs();
        double average = (d.Length - 1) * Freq / (d[^1] - d[0]);
        var perSecond = new List<int>();
        for (int s = 0; s < seconds - 1; s++)
        {
            long a = d[0] + (long)(s * Freq), b = a + (long)Freq;
            perSecond.Add(d.Count(x => x >= a && x < b));
        }
        var gaps = d.Zip(d.Skip(1), (a, b) => (b - a) / Freq * 1000).Order().ToArray();
        Console.WriteLine($"== {(normal ? "NORMAL 20-22" : $"BLATANT {cps}")} CPS, ritmo {rhythm}, {seconds} s, {d.Length} clics ==");
        double meanGap = gaps.Average();
        Console.WriteLine($"Variación entre clics: +/-{Math.Sqrt(gaps.Average(g => (g - meanGap) * (g - meanGap))) / meanGap * 100:0.0} %");
        Console.WriteLine($"Promedio {average:0.00} | por segundo: mínimo {perSecond.Min()}, máximo {perSecond.Max()} | contador de DLN {shown:0.0}");
        Console.WriteLine($"Entre clics (ms): mín {gaps[0]:0.0}, p1 {gaps[gaps.Length / 100]:0.0}, mediana {gaps[gaps.Length / 2]:0.0}, p99 {gaps[gaps.Length * 99 / 100]:0.0}, máx {gaps[^1]:0.0}");
        Console.WriteLine($"CPU: {cpuShare:0.0} % de un núcleo");
        if (normal) Check("Promedio entre 20 y 22", average is >= 20 and <= 22);
        else Check($"Promedio a menos de 1 CPS de {cps}", Math.Abs(average - cps) < 1);
        Check("Sin pausas raras (máx < 2 períodos)", gaps[^1] < 2000.0 / (normal ? 20 : cps), $"{gaps[^1]:0.0} ms");
        Check("Botón suelto al final", !Pressed());
    }

    // ---------- Normal y blatant no se mezclan ----------

    /// <summary>Solo el estado, sin mouse.</summary>
    private static void ModesTest()
    {
        using var engine = new ClickEngine();
        var s = new Session(new Settings(), engine);
        void Is(string name, bool on, bool blatant) => Check(name, s.Enabled == on && s.Blatant == blatant, $"encendido {s.Enabled}, blatant {s.Blatant}");
        s.Do(HotkeyAction.Toggle); s.Do(HotkeyAction.Blatant); Is("Normal y F8: blatant", true, true);
        s.Do(HotkeyAction.Blatant); Is("F8 otra vez: normal", true, false);
        s.Do(HotkeyAction.Blatant); s.Do(HotkeyAction.Toggle); Is("Blatant y F6: todo apagado", false, false);
        s.Do(HotkeyAction.Toggle); Is("F6 prende siempre en normal", true, false);
        s.Do(HotkeyAction.Toggle); s.Do(HotkeyAction.Blatant); Is("Apagado y F8: blatant directo", true, true);
        s.Do(HotkeyAction.Blatant); Is("F8 otra vez: vuelve a apagado", false, false);
        s.Do(HotkeyAction.Blatant); s.Do(HotkeyAction.Emergency); s.Do(HotkeyAction.Blatant); Is("Después de la emergencia F8 no prende", false, false);
        s.Do(HotkeyAction.Toggle); Is("Después de la emergencia F6 prende en normal", true, false);
        Console.WriteLine(_failures == 0 ? "RESULTADO: OK" : $"RESULTADO: {_failures} FALLAS");
    }

    /// <summary>Cambia de modo muchas veces sin soltar el botón y revisa cada clic.</summary>
    private static void Switches(TestWindow area)
    {
        using var rig = new Rig(area.Handle);
        var s = rig.Session;
        s.Settings.BlatantCps = 40;
        s.Do(HotkeyAction.Toggle);
        Thread.Sleep(200);
        area.Clear();
        Finger(true);
        Thread.Sleep(600);
        var rng = new Random(3);
        double worstNormal = double.MaxValue, slowest = 0, worstShown = 0;
        int wrong = 0;
        for (int i = 0; i < 24; i++)
        {
            s.Do(HotkeyAction.Blatant);
            long from = Stopwatch.GetTimestamp();
            Thread.Sleep(rng.Next(450, 700));
            double shown = MouseHook.MeasureCps();
            long to = Stopwatch.GetTimestamp();
            double want = s.Blatant ? 40 : 21;
            worstShown = Math.Max(worstShown, Math.Abs(shown - want) / want);
            // El primer intervalo es la transición; los demás tienen que ser solo del modo nuevo
            var d = area.Downs().Where(x => x >= from && x <= to).ToArray();
            var gaps = d.Zip(d.Skip(1), (a, b) => (b - a) / Freq * 1000).ToArray();
            wrong += gaps.Count(g => s.Blatant ? g > 34 : g < 40);
            if (!s.Blatant) worstNormal = Math.Min(worstNormal, gaps.Min());
            slowest = Math.Max(slowest, gaps.Max());
        }
        // Toques rápidos de F8, como sin querer
        for (int i = 0; i < 40; i++) { s.Do(HotkeyAction.Blatant); Thread.Sleep(rng.Next(5, 40)); }
        area.Clear(); Thread.Sleep(1000);
        int after = area.Downs().Length;
        s.Do(HotkeyAction.Blatant); s.Do(HotkeyAction.Toggle); Thread.Sleep(60);
        area.Clear(); Thread.Sleep(400);
        int off = area.Downs().Length;
        s.Do(HotkeyAction.Toggle); Thread.Sleep(100);
        area.Clear(); Thread.Sleep(1000);
        int again = area.Downs().Length;
        Finger(false); Thread.Sleep(80);
        // Cambiar con el botón suelto y volver a apretar
        int bad = 0; string rates = "";
        for (int i = 0; i < 20; i++)
        {
            s.Do(HotkeyAction.Blatant);
            Thread.Sleep(rng.Next(0, 60));
            double r = Rate(area, 500);
            if (Math.Abs(r - (s.Blatant ? 40 : 21)) > 2) { bad++; rates += $" {r:0.0}"; }
        }
        Check("20 cambios con el botón suelto: arranca en el modo nuevo", bad == 0, $"{bad} mal{rates}");
        Check("24 cambios sin soltar: cada clic es de un solo modo", wrong == 0, $"{wrong} mezclados; normal nunca más junto que {worstNormal:0.0} ms, pausa más larga {slowest:0.0} ms");
        Check("El contador muestra solo el modo actual", worstShown < 0.08, $"peor diferencia {worstShown:P0}");
        Check("40 toques rápidos de F8: queda en normal", after is >= 20 and <= 22, $"{after} clics en 1 s");
        Check("Blatant y F6: para del todo", off == 0, $"{off}");
        Check("F6 otra vez: vuelve en normal", again is >= 20 and <= 22, $"{again} clics en 1 s");
        Check("Botón suelto al final", !Pressed());
    }

    /// <summary>Mantiene apretado mientras mueve el mouse, como jugando.</summary>
    private static int Moving(TestWindow area, int ms)
    {
        area.Center(); area.Clear();
        Finger(true);
        var sw = Stopwatch.StartNew();
        for (int k = 0; sw.ElapsedMilliseconds < ms; k++)
        {
            var i = new Native.INPUT { mi = new Native.MOUSEINPUT { dx = k % 40 < 20 ? 2 : -2, dwFlags = Native.MOUSEEVENTF_MOVE } };
            Native.SendInput(1, &i, sizeof(Native.INPUT));
            Thread.Sleep(10);
        }
        Finger(false); Thread.Sleep(80);
        return area.Downs().Length;
    }

    // ---------- Jitter ----------

    private static void JitterTest(TestWindow area)
    {
        using var rig = new Rig(area.Handle);
        var s = rig.Session.Settings;
        (s.Jitter, s.JitterX, s.JitterY) = (true, 5, 5);
        rig.Session.Do(HotkeyAction.Toggle);
        Thread.Sleep(200);
        area.Center();
        var start = Cursor();
        int maxX = 0, maxY = 0, moves = 0;
        var last = start;
        Finger(true);
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < 20)
        {
            var p = Cursor();
            maxX = Math.Max(maxX, Math.Abs(p.X - start.X));
            maxY = Math.Max(maxY, Math.Abs(p.Y - start.Y));
            if (p.X != last.X || p.Y != last.Y) moves++;
            last = p;
            Thread.Sleep(5);
        }
        Finger(false);
        Thread.Sleep(200);
        var end = Cursor();
        Console.WriteLine($"Jitter 5/5 durante 20 s: {moves} movimientos, alcance {maxX}/{maxY} px, desvío final {end.X - start.X}/{end.Y - start.Y} px");
        Check("Se mueve", moves > 50);
        Check("Desvío final de 2 px o menos", Math.Abs(end.X - start.X) <= 2 && Math.Abs(end.Y - start.Y) <= 2);
        Thread.Sleep(300);
        var rest = Cursor();
        Check("Quieto al soltar", rest.X == end.X && rest.Y == end.Y);

        area.Center();
        var origin = Cursor();
        for (int i = 0; i < 30; i++) { Finger(true); Thread.Sleep(350); Finger(false); Thread.Sleep(60); }
        var many = Cursor();
        Check("30 veces seguidas: el desvío no se acumula", Math.Abs(many.X - origin.X) <= 3 && Math.Abs(many.Y - origin.Y) <= 3,
            $"{many.X - origin.X}/{many.Y - origin.Y} px");
    }

    // ---------- Seguridad ----------

    private static void Safety(TestWindow area)
    {
        var other = new TestWindow("DLN - otra ventana", 1);
        using (var rig = new Rig(area.Handle))
        {
            var ses = rig.Session;
            ses.Settings.BlatantCps = 50;

            area.Focus();
            area.Clear();
            Finger(true); Thread.Sleep(500); Finger(false); Thread.Sleep(100);
            Check("Apagado no hace clics", area.Downs().Length == 1);

            ses.Do(HotkeyAction.Toggle);
            ses.Do(HotkeyAction.Blatant);

            // Soltar muchas veces en momentos al azar, a 50 CPS
            var rng = new Random(1);
            int stuck = 0, late = 0; double worst = 0, firstClick = 0;
            for (int i = 0; i < 150; i++)
            {
                area.Clear();
                Finger(true);
                Thread.Sleep(rng.Next(20, 160));
                Finger(false);
                long released = Stopwatch.GetTimestamp();
                Thread.Sleep(70);
                if (Pressed()) stuck++;
                var d = area.Downs();
                if (d.Length > 1) firstClick = Math.Max(firstClick, (d[1] - d[0]) / Freq * 1000);
                double after = d.Length == 0 ? 0 : (d[^1] - released) / Freq * 1000;
                worst = Math.Max(worst, after);
                if (after > 10) late++;
            }
            Check("150 veces soltado: nunca quedó pegado", stuck == 0, $"{stuck} pegados");
            Check("150 veces soltado: para enseguida", late == 0, $"peor caso {worst:0.0} ms");
            Check("Arranca apenas se aprieta", firstClick < 40, $"primer clic automático a {firstClick:0.0} ms como mucho");

            // Blatant apagado: vuelve a 20-22, también al apretar de nuevo
            ses.Do(HotkeyAction.Blatant);
            Check("Al apagar blatant vuelve a lo normal", Rate(area, 3000) is >= 19.5 and <= 22.2, $"{_rate:0.0} CPS, {area.Downs().Length} clics, toques reales {MouseHook.RealTouches}");

            int moving = Moving(area, 3000);
            Check("Moviendo el mouse no se frena", moving is >= 61 and <= 67, $"{moving} clics en 3 s");

            // Cursor visible
            area.Clear();
            Finger(true); Thread.Sleep(400);
            area.ShowArrow(true); Thread.Sleep(60); area.Clear(); Thread.Sleep(600);
            int whileVisible = area.Downs().Length;
            area.ShowArrow(false); Thread.Sleep(500);
            int resumed = area.Downs().Length;
            Finger(false); Thread.Sleep(80);
            Check("Cursor visible: pausa", whileVisible == 0, $"{whileVisible} clics");
            Check("Cursor oculto otra vez: sigue", resumed > 5, $"{resumed} clics");

            // Inventario: el cursor aparece justo después de tocar la E
            int Count(int ms) { area.Clear(); Thread.Sleep(ms); return area.Downs().Length; }
            void OpenInventory() { Key(0x45, 0x12, true); Thread.Sleep(40); Key(0x45, 0x12, false); area.ShowArrow(true); Thread.Sleep(80); }
            void CloseMenu() { area.ShowArrow(false); Thread.Sleep(80); }

            Finger(true); Thread.Sleep(300);
            OpenInventory();
            int inside = Count(1000);
            CloseMenu();
            int back = Count(500);
            Finger(false); Thread.Sleep(80);
            Check("Inventario abierto en pleno PvP: sigue a 20-22", inside is >= 19 and <= 23, $"{inside} en 1 s");
            Check("Al cerrar el inventario sigue", back > 5, $"{back}");

            Thread.Sleep(450);
            Finger(true); Thread.Sleep(300);
            area.ShowArrow(true); Thread.Sleep(80); // chat o menú: sin tocar la E
            int chat = Count(500);
            Finger(false); CloseMenu();
            Check("Chat o menú: no hace clics", chat == 0, $"{chat}");

            OpenInventory(); Thread.Sleep(450); area.Clear();
            Finger(true); Thread.Sleep(100); Finger(false); Thread.Sleep(80);
            int tap = area.Downs().Length;
            Finger(true); Thread.Sleep(300);
            int fresh = Count(500);
            Finger(false); Thread.Sleep(60);
            int afterUp = Count(300);
            Check("Inventario: un toque es un solo clic", tap == 1, $"{tap}");
            Check("Inventario: mantener hace clics y para al soltar", fresh > 5 && afterUp == 0 && !Pressed(), $"{fresh} y {afterUp}");
            ses.Settings.Refill = false; ses.Refresh();
            Finger(true); Thread.Sleep(300);
            int off = Count(400);
            ses.Settings.Refill = true; ses.Refresh();
            Finger(false); Thread.Sleep(60);
            Check("Con la opción apagada no hace clics en el inventario", off == 0, $"{off}");
            Finger(true); Thread.Sleep(80); CloseMenu();
            int menu = Count(400);
            Finger(false); Thread.Sleep(80);
            Check("Cerrar un menú con un clic no arranca los clics", menu == 0, $"{menu}");

            // Pausa para picar: sin clics y con el botón apretado
            Finger(true); Thread.Sleep(400);
            ses.Do(HotkeyAction.Pause); Thread.Sleep(60); area.Clear(); Thread.Sleep(500);
            Check("Pausa: sin clics y el botón sigue apretado para picar", area.Downs().Length == 0 && Pressed());
            ses.Do(HotkeyAction.Pause); Thread.Sleep(400);
            Check("Al quitar la pausa sigue", area.Downs().Length > 4);

            // Mientras el refill usa el mouse, el clicker espera con el botón suelto
            ClickEngine.Suspended = true; Thread.Sleep(60); area.Clear(); Thread.Sleep(400);
            Check("Durante el refill no hace clics", area.Downs().Length == 0 && !Pressed());
            ClickEngine.Suspended = false; Thread.Sleep(400);
            Check("Después del refill sigue solo", area.Downs().Length > 5, $"{area.Downs().Length}");

            // Emergencia
            ses.Do(HotkeyAction.Emergency); Thread.Sleep(30); area.Clear(); Thread.Sleep(500);
            Check("Emergencia: detiene todo", area.Downs().Length == 0 && !ses.Enabled && !ses.Blatant);
            Finger(false); Thread.Sleep(60);
            Check("Emergencia: botón suelto", !Pressed());
            ses.Do(HotkeyAction.Toggle);

            // La PC se traba medio segundo
            Finger(true); Thread.Sleep(500);
            ClickEngine.TestStallMs = 500; Thread.Sleep(520);
            area.Clear(); Thread.Sleep(1000);
            int afterStall = area.Downs().Length;
            Finger(false); Thread.Sleep(80);
            Check("Tras un atraso no recupera clics de golpe", afterStall is >= 18 and <= 23, $"{afterStall} clics en el segundo siguiente");

            // Cambio de ventana con el botón apretado
            Finger(true); Thread.Sleep(500);
            other.Activate(); Thread.Sleep(60);
            bool switched = Native.GetForegroundWindow() == other.Handle;
            area.Clear(); other.Clear(); Thread.Sleep(600);
            Check("Cambio de ventana: para", switched && area.Downs().Length + other.Downs().Length == 0);
            area.Activate(); Thread.Sleep(500);
            Check("Al volver espera un clic nuevo", area.Downs().Length == 0);
            Finger(false); Thread.Sleep(80);
            Check("Cambio de ventana: botón suelto", !Pressed());

            other.Focus(); other.Clear();
            Finger(true); Thread.Sleep(500); Finger(false); Thread.Sleep(80);
            Check("En otra ventana no hace nada", other.Downs().Length == 1);

            // Cerrar con el botón apretado
            area.Focus(); area.Clear();
            Finger(true); Thread.Sleep(500);
            int before = area.Downs().Length;
            rig.Dispose();
            area.Clear(); Thread.Sleep(500);
            Check("Cierre del motor: para", before > 5 && area.Downs().Length == 0);
            Finger(false); Thread.Sleep(80);
            Check("Cierre del motor: botón suelto", !Pressed());
        }

        // El programa se cierra a la fuerza, como desde el Administrador de tareas
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"hijo {area.Handle}") { UseShellExecute = false, CreateNoWindow = true })!;
        Thread.Sleep(2000);
        area.Focus(); area.Clear();
        Finger(true); Thread.Sleep(600);
        int alive = area.Downs().Length;
        child.Kill(); child.WaitForExit();
        area.Clear(); Thread.Sleep(500);
        int dead = area.Downs().Length;
        Finger(false); Thread.Sleep(80);
        Check("Cierre a la fuerza: para y queda suelto", alive > 5 && dead == 0 && !Pressed(), $"antes {alive} clics, después {dead}");
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    private static void Key(byte vk, byte scan, bool down) => keybd_event(vk, scan, down ? 0u : 2u, 0);

    private static double _rate;
    private static double Rate(TestWindow area, int ms)
    {
        area.Clear();
        Finger(true); Thread.Sleep(ms); Finger(false); Thread.Sleep(80);
        var d = area.Downs();
        return _rate = (d.Length - 1) * 1000.0 / ms; // sobre todo el tiempo apretado: si se frena a mitad de camino, se nota
    }

    private static void Child(nint target)
    {
        using var rig = new Rig(target);
        rig.Session.Do(HotkeyAction.Toggle);
        Thread.Sleep(20000);
    }

    // ---------- Minecraft real: usar solo en un mundo de un jugador ----------

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, int* rect);

    private static void Tap(byte vk, byte scan)
    {
        keybd_event(vk, scan, 0, 0); Thread.Sleep(60); keybd_event(vk, scan, 2, 0); Thread.Sleep(400);
    }

    private static void Look(int dy)
    {
        for (int k = 0; k < 40; k++)
        {
            var i = new Native.INPUT { mi = new Native.MOUSEINPUT { dy = dy, dwFlags = Native.MOUSEEVENTF_MOVE } };
            Native.SendInput(1, &i, sizeof(Native.INPUT));
            Thread.Sleep(8);
        }
    }

    private static void RealGame()
    {
        var game = GameWindows.List(false).FirstOrDefault();
        if (game is null || Native.GetForegroundWindow() != game.Handle) { Check("Minecraft al frente", false); return; }
        using var probe = new CursorProbe();
        using var rig = new Rig(game.Handle);
        rig.Session.Do(HotkeyAction.Toggle);
        int* r = stackalloc int[4];
        GetWindowRect(game.Handle, r);
        long Clicks(int ms) { long a = MouseHook.OwnSeen; Thread.Sleep(ms); return MouseHook.OwnSeen - a; }
        try
        {
            if (!probe.IsVisible()) Tap(0x45, 0x12);
            if (!probe.IsVisible()) { Check("Inventario abierto al empezar", false); return; }
            SetCursorPos(r[0] + 100, r[1] + 400); Thread.Sleep(150); // fuera de los casilleros
            Finger(true); long inv = Clicks(700); Finger(false); Thread.Sleep(100);
            Check("Con el inventario abierto no hace clics", inv == 0, $"{inv}");

            Tap(0x1B, 0x01); // Esc cierra el inventario
            Check("Jugando se detecta el cursor oculto", !probe.IsVisible());
            if (probe.IsVisible()) return;
            Look(-15); // al cielo, para no romper bloques
            Finger(true);
            long play = Clicks(5000);
            Check("Jugando hace clics a 20-22", play is >= 98 and <= 112, $"{play / 5.0:0.0} CPS");
            Tap(0x45, 0x12); // E abre el inventario con el clic apretado
            Check("Se detecta el inventario", probe.IsVisible());
            long open = Clicks(700);
            Check("Al abrir el inventario se pausa", open == 0, $"{open}");
            Finger(false); Thread.Sleep(100);
            Check("Botón suelto", !Pressed());
        }
        finally { Finger(false); }
    }

    /// <summary>En un mundo de un jugador, con el inventario abierto, el ítem arriba y lugares vacíos en la barra.</summary>
    private static void RealRefill()
    {
        nint game = 0;
        if (GameWindows.List(false).FirstOrDefault() is { } first0)
        {
            ShowWindow(first0.Handle, 6); Thread.Sleep(300);
            ShowWindow(first0.Handle, 9); Native.SetForegroundWindow(first0.Handle);
        }
        for (int i = 0; i < 120 && game == 0; i++)
        {
            var g = GameWindows.List(false).FirstOrDefault(w => w.Handle == Native.GetForegroundWindow());
            if (g is null) Thread.Sleep(500); else game = g.Handle;
        }
        if (game == 0) { Check("Minecraft al frente", false); return; }
        Console.WriteLine("Minecraft al frente");
        Thread.Sleep(1500);
        // Si perdés el foco, se corta: las teclas no tienen que ir a otro programa
        void Tap(byte vk, byte scan)
        {
            if (Native.GetForegroundWindow() != game) throw new InvalidOperationException("Minecraft dejó de estar al frente");
            Program.Tap(vk, scan);
        }
        using var probe = new CursorProbe();
        using var rig = new Rig(game);
        rig.Session.Do(HotkeyAction.Toggle);
        (int sources, int free) Look(uint[] item)
        {
            SetAside(game); Thread.Sleep(250);
            var f = ScreenShot.Take(game) ?? throw new InvalidOperationException("no se ve la ventana"); var grid = InventoryVision.FindGrid(f);
            if (grid is null) return (-1, -1);
            var s = Enumerable.Range(0, 36).Select(i => InventoryVision.Read(f, grid, i)).ToArray();
            return (s.Take(27).Count(x => InventoryVision.Same(item, x)), s.Skip(27).Count(InventoryVision.IsEmpty));
        }
        bool Inventory() { SetAside(game); Thread.Sleep(300); return ScreenShot.Take(game) is { } f && InventoryVision.FindGrid(f) is not null; }
        if (probe.IsVisible() && !Inventory()) Tap(0x1B, 0x01); // menú de pausa
        if (!probe.IsVisible()) Tap(0x45, 0x12);
        SetAside(game); Thread.Sleep(300);
        var shot = ScreenShot.Take(game); var at = shot is null ? null : InventoryVision.FindGrid(shot);
        if (at is null) { Check("Encuentra el inventario", false); return; }
        var pick = Enumerable.Range(0, 27).Select(i => InventoryVision.Read(shot!, at, i)).FirstOrDefault(x => !InventoryVision.IsEmpty(x));
        if (pick is null) { Check("Hay un ítem arriba", false); return; }
        rig.Session.Settings.OtherItem = InventoryVision.Pack(pick);
        var before = Look(pick);
        Tap(0x45, 0x12);
        Console.WriteLine($"Antes: {before.sources} arriba, {before.free} vacíos en la barra. Inventario cerrado: {!probe.IsVisible()}");

        var refiller = new Refiller(rig.Session);
        using var done = new ManualResetEventSlim();
        string text = "";
        refiller.Finished += (t, _) => { text = t; done.Set(); };
        string Run() { text = "(sin respuesta)"; done.Reset(); refiller.Trigger(); done.Wait(4000); Thread.Sleep(150); return text; }

        Tap(0x54, 0x14); // chat
        if (Native.GetForegroundWindow() != game) throw new InvalidOperationException("Minecraft dejó de estar al frente");
        bool chat = probe.IsVisible();
        Check("Con el chat abierto no hace nada", chat && RunQuiet(), $"chat abierto {chat}");
        bool RunQuiet() { done.Reset(); refiller.Trigger(); return !done.Wait(900) && probe.IsVisible(); }
        if (chat) Tap(0x1B, 0x01);

        long t0 = Stopwatch.GetTimestamp();
        string first = Run();
        double ms = (Stopwatch.GetTimestamp() - t0) / Freq * 1000 - 150;
        Check("Cierra el inventario al terminar", !probe.IsVisible());
        Check("Mayúsculas suelta", Native.GetAsyncKeyState(0x10) >= 0);
        Tap(0x45, 0x12);
        var after = Look(pick);
        Tap(0x45, 0x12);
        int want = Math.Min(before.sources, before.free);
        Check("Pasó los ítems a la barra", want > 0 && after.sources == before.sources - want && after.free == before.free - want,
            $"{first} En {ms:0} ms. Quedan {after.sources} arriba y {after.free} vacíos");
        string second = Run();
        Check("Otra vez, sin nada para mover, no rompe nada", !probe.IsVisible(), second);
        refiller.Stop();
        Console.WriteLine(_failures == 0 ? "RESULTADO: OK" : $"RESULTADO: {_failures} FALLAS");
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);

    private static void PressV()
    {
        var item = PackItem.Current()!.Pixels;
        nint game = GameWindows.List(false)[0].Handle;
        ShowWindow(game, 6); Thread.Sleep(300); ShowWindow(game, 9); Native.SetForegroundWindow(game); Thread.Sleep(3500);
        void Need() { if (Native.GetForegroundWindow() != game) { Console.WriteLine("CORTADA: Minecraft no está al frente"); Environment.Exit(1); } }
        using var probe = new CursorProbe();
        (int up, int free, int bar, int other) Look()
        {
            Need(); SetAside(game); Thread.Sleep(250);
            var f = ScreenShot.Take(game)!; var g = InventoryVision.Locate(f, item);
            if (g is null) return (-1, -1, -1, -1);
            var s = Enumerable.Range(0, 36).Select(i => InventoryVision.Read(f, g, i)).ToArray();
            return (s.Take(27).Count(x => InventoryVision.Same(item, x)), s.Skip(27).Count(InventoryVision.IsEmpty), s.Skip(27).Count(x => InventoryVision.Same(item, x)), s.Count(x => !InventoryVision.IsEmpty(x) && !InventoryVision.Same(item, x)));
        }
        Need();
        if (probe.IsVisible() && Look().up < 0) Tap(0x1B, 0x01);
        if (!probe.IsVisible()) Tap(0x45, 0x12);
        var a = Look(); Need(); Tap(0x45, 0x12);
        Console.WriteLine($"Antes: {a.up} pociones arriba, {a.free} huecos, {a.bar} en la barra, {a.other} de otros. Inventario cerrado: {!probe.IsVisible()}");
        Need(); var sw = Stopwatch.StartNew(); keybd_event(0x56, 0x2F, 0, 0); Thread.Sleep(60); keybd_event(0x56, 0x2F, 2, 0);
        bool opened = false; while (sw.ElapsedMilliseconds < 2500) { bool v = probe.IsVisible(); if (v) opened = true; else if (opened) break; Thread.Sleep(5); }
        Console.WriteLine($"V: abrió {opened}, cerró {!probe.IsVisible()}, {sw.ElapsedMilliseconds} ms");
        Thread.Sleep(300); Need(); if (!probe.IsVisible()) Tap(0x45, 0x12);
        var b = Look(); // queda abierto para mirar cómo quedó
        Check("V baja las pociones a los huecos", b.up < a.up && a.up - b.up == b.bar - a.bar, $"arriba {a.up} -> {b.up}, en la barra {a.bar} -> {b.bar}");
    }

    private static void SetAside(nint game)
    {
        var p = new Native.POINT { X = 12, Y = 300 };
        Native.ClientToScreen(game, &p);
        SetCursorPos(p.X, p.Y);
    }

    /// <summary>Un juego de mentira que pierde toques o responde tarde. No usa el teclado ni el mouse.</summary>
    private static void OpenTest()
    {
        void Case(string name, bool open, int lost, int delay, bool works, int presses, int maxMs, int focusLostAt = int.MaxValue)
        {
            var clock = Stopwatch.StartNew();
            var due = new List<long>();
            int count = 0;
            bool Visible() => due.Count(t => clock.ElapsedMilliseconds >= t) % 2 == (open ? 1 : 0); // la tecla abre y cierra
            bool CaughtUp() { Thread.Sleep(20); return due.All(t => clock.ElapsedMilliseconds >= t); }
            void Press() { if (++count > lost) due.Add(clock.ElapsedMilliseconds + delay); Thread.Sleep(Refiller.HoldMs); }
            bool Ok() => clock.ElapsedMilliseconds < focusLostAt;
            bool result = open ? Refiller.Open(Press, Visible, Ok, CaughtUp) : Refiller.Close(Press, Visible, Ok, CaughtUp);
            long ms = clock.ElapsedMilliseconds;
            Thread.Sleep(200); // que no quede un toque de más por llegar
            Check((open ? "Abrir: " : "Cerrar: ") + name, result == works && count == presses && ms <= maxMs && (!works || Visible() == open), $"{count} toques, {ms} ms");
        }
        Case("normal, un solo toque", true, 0, 30, true, 1, 250);
        Case("tarda 750 ms, un solo toque", true, 0, 750, true, 1, 1000);
        Case("tarda 1000 ms, no lo cierra", true, 0, 1000, true, 1, 1300);
        Case("tarda 2000 ms, no lo cierra", true, 0, 2000, true, 1, 2400);
        Case("se pierde un toque, reintenta", true, 1, 40, true, 2, 1400);
        Case("se pierden dos, reintenta", true, 2, 40, true, 3, 2500);
        Case("nunca abre, para a los tres", true, 9, 0, false, 3, 3500);
        Case("juego trabado, no insiste", true, 0, 60000, false, 1, 3600);
        Case("se pierde el foco, no insiste", true, 9, 0, false, 1, 500, focusLostAt: 300);
        Case("normal, un solo toque", false, 0, 30, true, 1, 250);
        Case("tarda 1000 ms, no lo reabre", false, 0, 1000, true, 1, 1300);
        Case("tarda 2000 ms, no lo reabre", false, 0, 2000, true, 1, 2400);
        Case("se pierde un toque, reintenta", false, 1, 40, true, 2, 1400);

        // Una ventana de verdad que atiende 4 veces por segundo, como un juego a 4 FPS
        nint window = 0; int frames = 0; bool quit = false, stuck = false;
        var slow = new Thread(() =>
        {
            window = CreateWindowExW(0, "STATIC", "DLN prueba", 0, 0, 0, 10, 10, 0, 0, 0, 0);
            byte* msg = stackalloc byte[64];
            while (!Volatile.Read(ref quit))
            {
                if (!Volatile.Read(ref stuck)) { while (PeekMessageW(msg, 0, 0, 0, 1)) { } Interlocked.Increment(ref frames); }
                Thread.Sleep(250);
            }
        }) { IsBackground = true };
        slow.Start();
        while (Volatile.Read(ref frames) == 0) Thread.Sleep(10);
        int before = Volatile.Read(ref frames);
        bool caught = Refiller.CaughtUp(window);
        int passed = Volatile.Read(ref frames) - before;
        Check("A 4 FPS espera cuadros enteros antes de decidir", caught && passed >= 2, $"{passed} cuadros");
        Volatile.Write(ref stuck, true); Thread.Sleep(300);
        Check("Si la ventana está trabada, lo nota", !Refiller.CaughtUp(window));
        Volatile.Write(ref quit, true);

        // Inventario o chat: se simula el tiempo, en ms
        bool Watch(params (long at, bool key, bool visible)[] steps)
        {
            InventoryWatch.Update(false, false, _watchTime += 100000);
            foreach (var (at, key, visible) in steps) InventoryWatch.Update(key, visible, _watchTime + at);
            return InventoryWatch.Open;
        }
        Check("Inventario que aparece a los 50 ms", Watch((0, true, false), (50, false, true)));
        Check("Inventario que aparece a los 1500 ms", Watch((0, true, false), (1500, false, true)));
        Check("Inventario que sigue abierto un rato", Watch((0, true, false), (900, false, true), (9000, false, true)));
        Check("Chat sin tocar la E: no es el inventario", !Watch((0, false, false), (50, false, true)));
        Check("Cerrar con E y abrir el chat enseguida: no es el inventario", !Watch((0, true, false), (50, false, true), (600, true, true), (650, false, false), (900, false, true)));
        Check("Cerrar rápido con E y abrir el chat: no es el inventario", !Watch((0, true, false), (50, false, true), (600, true, false), (900, false, true)));
        Check("Escribir una e en el chat no lo vuelve inventario", !Watch((0, false, true), (300, true, true), (600, false, true)));
        Console.WriteLine(_failures == 0 ? "RESULTADO: OK" : $"RESULTADO: {_failures} FALLAS");
    }

    private static long _watchTime;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(byte* msg, nint hwnd, uint min, uint max, uint remove);

    /// <summary>Todos los resource packs instalados: dibuja el inventario con cada uno, sobre fondo revuelto, y busca la poción.</summary>
    private static void PacksTest(string? learned)
    {
        string mc = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
        string[] jar = [.. new[] { "1.7.10", "1.8.9" }.Select(v => $@"{mc}\versions\{v}\{v}.jar").Where(System.IO.File.Exists)];
        if (learned is not null && InventoryVision.Unpack(learned) is { } real)
            Console.WriteLine($"Pack puesto: {PackItem.Current()?.Pack}; parecido con la poción real de la pantalla: {(PackItem.Current() is { } now ? InventoryVision.Likeness(now.Pixels, real) : 0):0.00}");
        (string name, uint color)[] others = [("velocidad", 0x7CAFC6), ("fuego", 0xE49A3A), ("fuerza", 0x932423), ("daño", 0x430A09), ("veneno", 0x4E9331), ("regeneración", 0xCD5CAB)];
        int good = 0, unread = 0; var bad = new List<string>();
        foreach (string pack in System.IO.Directory.GetFileSystemEntries($@"{mc}\resourcepacks").Where(p => p.EndsWith(".zip") || System.IO.Directory.Exists(p)))
        {
            string[] sources = [pack, .. jar];
            if (PackItem.Load(sources, PackItem.HealingColor) is not { } heal) { unread++; continue; }
            var icons = others.Select(o => PackItem.Load(sources, o.color)!.Pixels).ToArray();
            var rng = new Random(7);
            int w = 1280, h = 720, s = 3; var want = new SlotGrid(399, 363, s);
            var px = new uint[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = (uint)((i / 24 * 7919 ^ i / w / 24 * 104729) & 0x5F5F5F);
            int[] reds = [0, 5, 13, 26, 28];
            for (int i = 0; i < 36; i++)
            {
                var (x0, y0) = want.Corner(i);
                for (int y = -s; y < 17 * s; y++) for (int x = -s; x < 17 * s; x++)
                    if (good % 2 == 0 && (x < 0 || y < 0 || x >= 16 * s || y >= 16 * s)) px[(y0 + y) * w + x0 + x] = 0x050505; // la mitad, sin bordes
                var icon = reds.Contains(i) ? heal.Pixels : i % 2 == 1 && i / 2 < icons.Length * 2 ? icons[i / 2 % icons.Length] : null;
                for (int y = 0; icon is not null && y < 16 * s; y++) for (int x = 0; x < 16 * s; x++)
                    if (icon[y / s * 16 + x / s] is var c and not 0) px[(y0 + y) * w + x0 + x] = c & 0xFFFFFF;
            }
            var f = new Frame(w, h, px);
            var g = InventoryVision.Locate(f, heal.Pixels);
            var hits = g is null ? [] : Enumerable.Range(0, 36).Where(i => InventoryVision.Same(heal.Pixels, InventoryVision.Read(f, g, i))).ToArray();
            var mixed = others.Where((_, i) => InventoryVision.Same(heal.Pixels, icons[i])).Select(o => o.name).ToArray();
            if (g == want && hits.SequenceEqual(reds) && mixed.Length == 0) good++;
            else bad.Add($"{System.IO.Path.GetFileName(pack)}: lugar {g == want}, encontró {hits.Length} de 5, confunde con [{string.Join(", ", mixed)}]");
        }
        Console.WriteLine($"Packs: {good} bien, {bad.Count} mal, {unread} sin poder leer");
        foreach (string b in bad) Console.WriteLine("  " + b);
        Check("Sirve con los packs instalados", good > 0 && bad.Count == 0);
    }

    // ---------- Reconocer el inventario (sin mouse) ----------

    private static void VisionTest(string? png)
    {
        // Dos "pociones" con la misma forma y distinto líquido, y un inventario dibujado en varios tamaños
        uint[] Potion(uint liquid) => [.. Enumerable.Range(0, 256).Select(i =>
        {
            int x = i % 16, y = i / 16, dx = x - 8, dy = y - 10;
            return dx * dx + dy * dy < 12 ? liquid : dx * dx + dy * dy < 24 ? 0xC8D0E0u : y is > 1 and < 6 && x is > 6 and < 10 ? 0x6B4A2Bu : 0u;
        })];
        var red = Potion(0xE02020); var green = Potion(0x30A030);
        int[] reds = [0, 5, 13, 26, 28], greens = [1, 14, 30];
        foreach (var (w, h) in new[] { (854, 480), (1280, 720), (1920, 1080), (1366, 705) })
            for (int s = 1; s <= Math.Min(w / 320, h / 240); s++)
                for (int layout = 0; layout < 3; layout++)
                {
                    int sw = (w + s - 1) / s, sh = (h + s - 1) / s;
                    int left = layout == 2 ? (sw - 195) / 2 + 9 : layout == 1 ? 160 + (sw - 376) / 2 + 8 : (sw - 176) / 2 + 8;
                    int top = layout == 2 ? (sh - 136) / 2 + 54 : (sh - 166) / 2 + 84;
                    var want = new SlotGrid(left * s, top * s, s);
                    var px = new uint[w * h];
                    var rng = new Random(s);
                    for (int i = 0; i < px.Length; i++) px[i] = (uint)(0x202830 + rng.Next(8) * 0x010101);
                    void Fill(int x, int y, int fw, int fh, uint c) { for (int yy = y; yy < y + fh; yy++) for (int xx = x; xx < x + fw; xx++) if (xx >= 0 && yy >= 0 && xx < w && yy < h) px[yy * w + xx] = c; }
                    Fill(want.X - 8 * s, want.Y - 8 * s, 176 * s, 90 * s, 0xC6C6C6);
                    for (int i = 0; i < 36; i++)
                    {
                        var (x, y) = want.Corner(i);
                        Fill(x - s, y - s, 17 * s, 17 * s, 0x373737); Fill(x, y, 17 * s, 17 * s, 0xFFFFFF); Fill(x, y, 16 * s, 16 * s, 0x8B8B8B);
                        var icon = reds.Contains(i) ? red : greens.Contains(i) ? green : null;
                        if (icon is not null) for (int k = 0; k < 256; k++) if (icon[k] != 0) Fill(x + k % 16 * s, y + k / 16 * s, s, s, icon[k]);
                    }
                    var f = new Frame(w, h, px);
                    var g = InventoryVision.FindGrid(f);
                    bool ok = g == want;
                    if (ok)
                    {
                        var item = InventoryVision.Unpack(InventoryVision.Pack(InventoryVision.Read(f, g!, 0)))!;
                        var slots = Enumerable.Range(0, 36).Select(i => InventoryVision.Read(f, g!, i)).ToArray();
                        ok = Enumerable.Range(0, 36).Where(i => InventoryVision.Same(item, slots[i])).SequenceEqual(reds)
                            && Enumerable.Range(0, 36).Count(i => InventoryVision.IsEmpty(slots[i])) == 36 - reds.Length - greens.Length;
                    }
                    Check($"{w}x{h} escala {s} {(layout == 0 ? "supervivencia" : layout == 1 ? "con efectos" : "creativo")}", ok, $"{g}");
                }
        // Inventario transparente: se ve el juego detrás, los bordes apenas oscurecen y el ítem se eligió sobre fondo liso
        for (int seed = 0; seed < 12; seed++)
        {
            var rng = new Random(seed);
            int w = 1280, h = 720, s = 3; var want = new SlotGrid(399, 363, s);
            var px = new uint[w * h];
            for (int by = 0; by < h; by += 24) for (int bx = 0; bx < w; bx += 24)
            {
                uint c = (uint)(rng.Next(130) << 16 | rng.Next(130) << 8 | rng.Next(130));
                for (int y = by; y < Math.Min(h, by + 24); y++) for (int x = bx; x < Math.Min(w, bx + 24); x++) px[y * w + x] = c;
            }
            for (int i = 0; i < 36; i++)
            {
                var (x0, y0) = want.Corner(i);
                for (int y = -s; y < 17 * s; y++) for (int x = -s; x < 17 * s; x++)
                    if (x < 0 || y < 0 || x >= 16 * s || y >= 16 * s) px[(y0 + y) * w + x0 + x] = 0x050505;
                var icon = reds.Contains(i) ? red : greens.Contains(i) ? green : null;
                for (int y = 0; icon is not null && y < 16 * s; y++) for (int x = 0; x < 16 * s; x++)
                    if (icon[y / s * 16 + x / s] is var c and not 0) px[(y0 + y) * w + x0 + x] = c;
            }
            var f = new Frame(w, h, px);
            uint[] item = [.. red.Select(c => c == 0 ? 0x8B8B8Bu : c)];
            var g = InventoryVision.Locate(f, item);
            Check($"Transparente {seed}", g == want && Enumerable.Range(0, 36).Where(i => InventoryVision.Same(item, InventoryVision.Read(f, g!, i))).SequenceEqual(reds), $"{g}");
        }
        if (png is not null)
        {
            var b = new System.Windows.Media.Imaging.FormatConvertedBitmap(System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(png)), PixelFormats.Bgr32, null, 0);
            var px = new uint[b.PixelWidth * b.PixelHeight];
            b.CopyPixels(px, b.PixelWidth * 4, 0);
            var f = new Frame(b.PixelWidth, b.PixelHeight, px);
            var sw = Stopwatch.StartNew();
            var g = InventoryVision.FindGrid(f);
            Console.WriteLine($"Captura real: {g} en {sw.Elapsed.TotalMilliseconds:0} ms");
            if (g is null) { Check("Encuentra el inventario real", false); }
            else
            {
                var slots = Enumerable.Range(0, 36).Select(i => InventoryVision.Read(f, g, i)).ToArray();
                int first = Array.FindIndex(slots, x => !InventoryVision.IsEmpty(x));
                for (int row = 0; row < 4; row++)
                    Console.WriteLine("  " + string.Join(" ", Enumerable.Range(row * 9, 9).Select(i => InventoryVision.IsEmpty(slots[i]) ? " -- " : $"{InventoryVision.Likeness(slots[first], slots[i]):0.00}")));
            }
        }
        Console.WriteLine(_failures == 0 ? "RESULTADO: OK" : $"RESULTADO: {_failures} FALLAS");
    }

    // ---------- Sonido (sin parlantes: se revisa la señal) ----------

    private static void SoundTest()
    {
        for (int kind = 0; kind < ClickSound.Names.Length; kind++)
        {
            if (kind == ClickSound.Custom) continue;
            const int rate = 48000, block = 480;
            var mixer = new ClickSound.Mixer(rate);
            var all = new List<float>();
            var buffer = new float[block * 2];
            double maxMs = 0;
            for (int b = 0; b < 500; b++) // 5 s; un clic cada 20 ms = 50 CPS
            {
                mixer.Trigger(kind, b % 2 == 0 ? ClickSound.Part.Press : ClickSound.Part.Release, 1);
                long t = Stopwatch.GetTimestamp();
                mixer.Read(buffer, 0, buffer.Length);
                if (b > 50) maxMs = Math.Max(maxMs, (Stopwatch.GetTimestamp() - t) / Freq * 1000);
                for (int i = 0; i < buffer.Length; i += 2) all.Add(buffer[i]);
            }
            float peak = all.Max(MathF.Abs);
            int silent = 0;
            for (int c = 0; c < 250; c++)
                if (all.Skip(c * 960).Take(960).Max(MathF.Abs) < 0.15f) silent++;
            // Un corte de voz se ve como un salto a cero: se compara el final de cada clic
            var one = new ClickSound.Mixer(rate);
            var tail = new float[rate / 5 * 2];
            int end = 0, t90 = 0;
            double note = 0, high = 0;
            for (int take = 0; take < 12; take++) // hay varias tomas de cada clic: vale la peor
            {
                one.Trigger(kind, take % 2 == 0 ? ClickSound.Part.Press : ClickSound.Part.Release, 1);
                one.Read(tail, 0, tail.Length);
                end = Array.FindLastIndex(tail, x => x != 0);
                // Un clic real se apaga en milésimas; un pitido tarda mucho más
                double total = 0, sum = 0; int n = 0;
                for (int i = 0; i < tail.Length; i += 2) total += tail[i] * tail[i];
                while (sum < total * 0.9) { sum += tail[n * 2] * tail[n * 2]; n++; }
                t90 = Math.Max(t90, n);
                // Sin pitido: ninguna nota fuerte por encima de 2500 Hz, donde el oído es más sensible
                var band = new double[320];
                for (int k = 1; k < band.Length; k++)
                {
                    double w = 2 * Math.PI * k * 50 / rate, re = 0, im = 0;
                    for (int i = 0; i < rate / 20; i++) { re += tail[i * 2] * Math.Cos(w * i); im += tail[i * 2] * Math.Sin(w * i); }
                    band[k] = re * re + im * im;
                }
                double all2 = band.Sum();
                high = Math.Max(high, band[100..].Sum() / all2);
                for (int k = 53; k < band.Length - 3; k++) note = Math.Max(note, band[(k - 3)..(k + 4)].Sum() / all2);
            }
            Console.WriteLine($"  {ClickSound.Names[kind]}: 90 % de la energía en {t90 * 1000.0 / rate:0.0} ms, la toma más larga");
            Check("  se apaga rápido", t90 < rate / 100);
            Check("  sin pitido", note < 0.08 && high < 0.03, $"nota aguda más fuerte {note:P1}, por encima de 5 kHz {high:P1}");
            Check($"Sonido {ClickSound.Names[kind]} a 50 CPS", peak < 1 && silent == 0 && Math.Abs(tail[end]) < 0.01f,
                $"pico {peak:0.00}, clics perdidos {silent}, dura {end / 2 * 1000 / rate} ms, mezcla máx {maxMs:0.00} ms de 10");
        }

        // "Mi sonido": un archivo bueno y uno que no es audio
        string good = System.IO.Path.GetTempFileName() + ".wav", bad = System.IO.Path.GetTempFileName() + ".wav";
        using (var w = new NAudio.Wave.WaveFileWriter(good, new NAudio.Wave.WaveFormat(44100, 16, 2)))
            for (int i = 0; i < 22050; i++) { float v = i < 4000 ? 0 : (float)(Math.Sin(i * 0.3) * Math.Exp(-(i - 4000) / 200.0)); w.WriteSample(v); w.WriteSample(v); }
        System.IO.File.WriteAllText(bad, "esto no es audio");
        using (var s = new ClickSound())
        {
            s.Configure(true, ClickSound.Custom, 0, good); Thread.Sleep(1500);
            Check("Mi sonido: carga un wav", !s.CustomFailed && !s.Failed);
            s.Configure(true, ClickSound.Custom, 0, bad); Thread.Sleep(1000);
            Check("Mi sonido: avisa si el archivo no sirve", s.CustomFailed);
            s.Configure(true, ClickSound.Custom, 0, good); Thread.Sleep(1000);
            Check("Mi sonido: se recupera al elegir otro", !s.CustomFailed);
        }
        System.IO.File.Delete(good); System.IO.File.Delete(bad);
        Console.WriteLine(_failures == 0 ? "RESULTADO: OK" : $"RESULTADO: {_failures} FALLAS");
    }

    // ---------- Herramientas ----------

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Native.POINT p);
    [DllImport("user32.dll")] internal static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] internal static extern bool ClipCursor(int* rect);

    private static Native.POINT Cursor() { GetCursorPos(out var p); return p; }
    private static bool Pressed() => Native.GetAsyncKeyState(1) < 0;

    internal static void Finger(bool down)
    {
        var i = new Native.INPUT
        {
            mi = new Native.MOUSEINPUT
            {
                dwFlags = down ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_LEFTUP,
                dwExtraInfo = MouseHook.TestFingerTag
            }
        };
        Native.SendInput(1, &i, sizeof(Native.INPUT));
    }

    /// <summary>El mismo armado que hace DLN.exe, con valores de fábrica.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly ClickSound Sound = new();
        public readonly ClickEngine Engine;
        public readonly Session Session;
        private readonly Hotkeys _hotkeys = new();
        private bool _done;

        public Rig(nint target)
        {
            if (!MouseHook.Start()) throw new InvalidOperationException("No se pudo poner el hook");
            Engine = new ClickEngine { Clicked = Sound.Press, Released = Sound.Release };
            Session = new Session(new Settings(), Engine);
            Session.SetTarget(target);
            _hotkeys.SetKeys([0, 0, 0, 0, 0x45, 0]);
            _hotkeys.Start();
        }

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            _hotkeys.Dispose();
            Engine.Dispose();
            MouseHook.Stop();
            Sound.Dispose();
        }
    }
}

/// <summary>Ventana que cuenta los clics que recibe. Su cursor es transparente, como en Minecraft 1.8.9.</summary>
internal sealed unsafe class TestWindow
{
    [DllImport("user32.dll")] private static extern nint CreateCursor(nint inst, int x, int y, int w, int h, byte[] and, byte[] xor);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint name);
    [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);

    private readonly Window _window;
    private readonly List<long> _downs = [];
    private readonly nint _blank, _arrow;
    private volatile bool _showArrow;
    private readonly int _x, _y;

    public nint Handle { get; }

    public TestWindow(string title, int slot)
    {
        _blank = CreateCursor(0, 0, 0, 32, 32, [.. Enumerable.Repeat((byte)0xFF, 128)], new byte[128]);
        _arrow = LoadCursorW(0, 32512);
        Window? w = null;
        nint handle = 0;
        double scale = 1;
        Application.Current.Dispatcher.Invoke(() =>
        {
            w = new Window
            {
                Title = title, Width = 420, Height = 300, Topmost = true, Left = 200 + slot * 460, Top = 200,
                ResizeMode = ResizeMode.NoResize, Background = Brushes.Indigo,
                Content = new System.Windows.Controls.TextBlock
                {
                    Text = title, Foreground = Brushes.White, FontSize = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20)
                }
            };
            w.SourceInitialized += (_, _) =>
            {
                var src = (HwndSource)PresentationSource.FromVisual(w)!;
                handle = src.Handle;
                scale = src.CompositionTarget!.TransformToDevice.M11;
                src.AddHook(Hook);
            };
            w.Show();
            ShowWindow(handle, 9); // por si Windows la abre minimizada
        });
        _window = w!;
        Handle = handle;
        _x = (int)((200 + slot * 460 + 210) * scale);
        _y = (int)(370 * scale);
        FixCursor();
    }

    private nint Hook(nint h, int msg, nint wp, nint lp, ref bool handled)
    {
        const int down = 0x201, doubleClick = 0x203, setCursor = 0x20;
        if (msg is down or doubleClick)
        {
            long t = Stopwatch.GetTimestamp();
            lock (_downs) _downs.Add(t);
        }
        else if (msg == setCursor)
        {
            SetCursor(_showArrow ? _arrow : _blank);
            handled = true;
            return 1;
        }
        return 0;
    }

    public void Clear() { lock (_downs) _downs.Clear(); }
    public long[] Downs() { lock (_downs) return [.. _downs]; }

    public void ShowArrow(bool show)
    {
        _showArrow = show;
        FixCursor();
        _window.Dispatcher.Invoke(() => SetCursor(show ? _arrow : _blank));
    }

    /// <summary>WPF vuelve a poner su flecha cada vez que se mueve el mouse, si no se le dice cuál usar.</summary>
    private void FixCursor() => _window.Dispatcher.Invoke(() =>
    {
        _window.ForceCursor = true;
        _window.Cursor = _showArrow ? System.Windows.Input.Cursors.Arrow
            : _blankWpf ??= System.Windows.Interop.CursorInteropHelper.Create(new Microsoft.Win32.SafeHandles.SafeFileHandle(_blank, false));
    });
    private System.Windows.Input.Cursor? _blankWpf;

    public void Activate() => _window.Dispatcher.Invoke(() => Native.SetForegroundWindow(Handle));

    /// <summary>Pone el cursor en el centro y no lo deja salir de la ventana.</summary>
    public void Center()
    {
        Program.ClipCursor(null);
        Program.SetCursorPos(_x, _y);
        int* r = stackalloc int[4] { _x - 100, _y - 60, _x + 100, _y + 60 };
        Program.ClipCursor(r);
        Thread.Sleep(50);
    }

    public void Focus()
    {
        Center();
        Program.Finger(true);
        Thread.Sleep(30);
        Program.Finger(false);
        Thread.Sleep(200);
        if (Native.GetForegroundWindow() != Handle) { Activate(); Thread.Sleep(200); Center(); }
        if (Native.GetForegroundWindow() != Handle) throw new InvalidOperationException("La ventana de prueba no quedó al frente");
    }
}
