using System.Diagnostics;

namespace DLN.Core;

internal sealed record GameWindow(nint Handle, string Title, string Process, string Class)
{
    public bool LooksLikeMinecraft =>
        Class is "LWJGL" or "GLFW30" ||
        Process.Equals("javaw", StringComparison.OrdinalIgnoreCase) ||
        Process.Equals("java", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Title}  ({Process})";
}

internal static class GameWindows
{
    /// <summary>Ventanas abiertas, con las que parecen Minecraft primero.</summary>
    public static List<GameWindow> List(bool all)
    {
        var found = new List<GameWindow>();
        uint own = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            string title = Native.WindowText(h);
            if (title.Length == 0) return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == own) return true;
            string name;
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; }
            var w = new GameWindow(h, title, name, Native.ClassName(h));
            if (all || w.LooksLikeMinecraft) found.Add(w);
            return true;
        }, 0);
        return [.. found.OrderByDescending(w => w.LooksLikeMinecraft).ThenBy(w => w.Title)];
    }

    /// <summary>Busca el juego elegido la última vez (el número de ventana cambia en cada arranque).</summary>
    public static GameWindow? FindAgain(string process, string cls, string title)
    {
        if (process.Length == 0)
        {
            // Primera vez: si hay un solo Minecraft abierto, no hace falta elegirlo.
            var games = List(false).Where(w => w.Class is "LWJGL" or "GLFW30").ToList();
            return games.Count == 1 ? games[0] : null;
        }
        var same = List(true).Where(w => w.Process == process && w.Class == cls).ToList();
        return same.FirstOrDefault(w => w.Title == title) ?? (same.Count == 1 ? same[0] : null);
    }
}
