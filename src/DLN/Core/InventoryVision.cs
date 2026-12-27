namespace DLN.Core;

/// <summary>Una captura de la ventana del juego: solo colores, como los ve cualquiera en la pantalla.</summary>
internal sealed record Frame(int Width, int Height, uint[] Pixels)
{
    public uint At(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height ? Pixels[y * Width + x] : 0;
}

/// <summary>Dónde están los 36 lugares del inventario. Del 0 al 26 los de arriba; del 27 al 35 la barra.</summary>
internal sealed record SlotGrid(int X, int Y, int Scale)
{
    public const int Main = 27, Total = 36;

    /// <summary>Esquina del interior del lugar, en píxeles de la ventana.</summary>
    public (int x, int y) Corner(int slot) =>
        (X + slot % 9 * 18 * Scale, Y + (slot < Main ? slot / 9 * 18 : 58) * Scale);

    public (int x, int y) Center(int slot)
    {
        var (x, y) = Corner(slot);
        return (x + 8 * Scale, y + 8 * Scale);
    }

    /// <summary>Qué lugar hay en ese punto, o -1.</summary>
    public int Hit(int px, int py)
    {
        for (int i = 0; i < Total; i++)
        {
            var (x, y) = Corner(i);
            if (px >= x && py >= y && px < x + 16 * Scale && py < y + 16 * Scale) return i;
        }
        return -1;
    }
}

/// <summary>Encuentra el inventario en una captura y reconoce un ítem por su dibujo.</summary>
internal static class InventoryVision
{
    public const int Side = 16, ItemPixels = Side * Side;
    private const double SameItem = 0.8;
    /// <summary>Marcas en el byte alto de los dibujos que salen del resource pack: qué píxel es del ítem y cuál es líquido.</summary>
    public const uint Solid = 0xFF000000, Liquid = 0xFE000000;

    /// <summary>Prueba las posiciones posibles del inventario y se queda con la que tiene los bordes en su lugar.</summary>
    public static SlotGrid? FindGrid(Frame f)
    {
        SlotGrid? best = null;
        double bestScore = 0.7; // menos que esto no es un inventario
        foreach (var g in Places(f))
        {
            double score = Score(f, g);
            if (score > bestScore + 0.02) (best, bestScore) = (g, score);
        }
        return best;
    }

    /// <summary>
    /// Busca el inventario por el ítem. Sirve con inventarios transparentes, donde los bordes casi no se ven:
    /// que el dibujo caiga justo en un lugar ya dice dónde está todo.
    /// </summary>
    public static SlotGrid? Locate(Frame f, uint[] item)
    {
        SlotGrid? best = null;
        double bestScore = 0;
        foreach (var g in Places(f))
        {
            int found = Enumerable.Range(0, SlotGrid.Total).Count(i => Same(item, Read(f, g, i)));
            if (found == 0) continue;
            double score = found + Score(f, g); // los bordes solo desempatan: hay packs que no los dibujan
            if (score > bestScore) (best, bestScore) = (g, score);
        }
        return best ?? FindGrid(f);
    }

    /// <summary>Todas las posiciones que puede tener el inventario según el tamaño de la ventana.</summary>
    private static IEnumerable<SlotGrid> Places(Frame f)
    {
        for (int s = Math.Min(f.Width / 320, f.Height / 240) is var max and > 0 ? max : 1; s >= 1; s--)
        {
            int w = (f.Width + s - 1) / s, h = (f.Height + s - 1) / s;
            (int x, int y)[] places =
            [
                ((w - 176) / 2 + 8, (h - 166) / 2 + 84),         // supervivencia
                (160 + (w - 376) / 2 + 8, (h - 166) / 2 + 84),   // supervivencia, corrido por los efectos de poción
                ((w - 195) / 2 + 9, (h - 136) / 2 + 54)          // creativo
            ];
            foreach (var (x, y) in places) yield return new SlotGrid(x * s, y * s, s);
        }
    }

    /// <summary>Parte de los bordes de los lugares que se ven donde tienen que estar.</summary>
    private static double Score(Frame f, SlotGrid g)
    {
        int found = 0, s = g.Scale, half = s / 2, size = 16 * s;
        for (int i = 0; i < SlotGrid.Total; i++)
        {
            var (x, y) = g.Corner(i);
            if (x < s || y < s || x + size + s > f.Width || y + size + s > f.Height) return 0;
            int left = 0, right = 0, top = 0, bottom = 0;
            for (int k = 1; k < 16; k += 2)
            {
                int d = k * s + half;
                if (Diff(f.At(x - s + half, y + d), f.At(x + half, y + d)) > 12) left++;
                if (Diff(f.At(x + size + half, y + d), f.At(x + size - s + half, y + d)) > 12) right++;
                if (Diff(f.At(x + d, y - s + half), f.At(x + d, y + half)) > 12) top++;
                if (Diff(f.At(x + d, y + size + half), f.At(x + d, y + size - s + half)) > 12) bottom++;
            }
            found += (left >= 6 ? 1 : 0) + (right >= 6 ? 1 : 0) + (top >= 6 ? 1 : 0) + (bottom >= 6 ? 1 : 0);
        }
        return found / (4.0 * SlotGrid.Total);
    }

    /// <summary>El dibujo de un lugar en 16x16, sin importar el tamaño de la interfaz.</summary>
    public static uint[] Read(Frame f, SlotGrid g, int slot)
    {
        var (x0, y0) = g.Corner(slot);
        var item = new uint[ItemPixels];
        int s = g.Scale, n = s * s;
        for (int i = 0; i < ItemPixels; i++)
        {
            uint r = 0, gr = 0, b = 0;
            for (int dy = 0; dy < s; dy++)
                for (int dx = 0; dx < s; dx++)
                {
                    uint p = f.At(x0 + i % Side * s + dx, y0 + i / Side * s + dy);
                    r += p >> 16 & 255; gr += p >> 8 & 255; b += p & 255;
                }
            item[i] = (uint)(r / n << 16 | gr / n << 8 | b / n);
        }
        return item;
    }

    public static bool IsEmpty(uint[] item) => Shape(item).Count(x => x) <= 6;

    /// <summary>Si el fondo es parejo, se puede separar el ítem para guardarlo.</summary>
    public static bool HasPlainBackground(uint[] item)
    {
        var shape = Shape(item);
        return Enumerable.Range(0, ItemPixels).Count(i => IsEdge(i) && shape[i]) <= 24;
    }

    /// <summary>Qué parte del ítem elegido se ve en ese lugar, de 0 a 1. El fondo del lugar no importa.</summary>
    public static double Likeness(uint[] item, uint[] slot)
    {
        var shape = Shape(item);
        int total = shape.Count(x => x);
        if (total == 0) return 0;
        bool Match(int i) => Diff(item[i], slot[i]) <= 48;
        double all = Enumerable.Range(0, ItemPixels).Count(i => shape[i] && Match(i)) / (double)total;
        // La botella es igual en todas las pociones: el líquido tiene que coincidir por su cuenta
        var liquid = Enumerable.Range(0, ItemPixels).Where(i => item[i] >> 24 == Liquid >> 24).ToArray();
        return liquid.Length == 0 ? all : Math.Min(all, liquid.Count(i => Diff(item[i], slot[i]) <= LiquidTolerance(item[i])) / (double)liquid.Length);
    }

    /// <summary>En los packs oscuros los rojos se parecen más entre sí, así que ahí se exige más.</summary>
    private static int LiquidTolerance(uint p) => Math.Min(48, 6 + (int)Math.Max(p >> 16 & 255, Math.Max(p >> 8 & 255, p & 255)) / 4);

    public static bool Same(uint[] item, uint[] slot) => Likeness(item, slot) >= SameItem;

    private static bool IsEdge(int i) => i < Side || i >= ItemPixels - Side || i % Side is 0 or Side - 1;

    /// <summary>Qué píxeles son del ítem: los que no tienen el color del fondo, que se toma del borde.</summary>
    private static bool[] Shape(uint[] item)
    {
        if (item.Any(p => p >> 24 != 0)) return [.. item.Select(p => p >> 24 != 0)];
        var edge = Enumerable.Range(0, ItemPixels).Where(IsEdge).Select(i => item[i]).ToArray();
        uint Median(int shift) => edge.Select(p => p >> shift & 255).Order().ElementAt(edge.Length / 2);
        uint background = Median(16) << 16 | Median(8) << 8 | Median(0);
        return [.. item.Select(p => Diff(p, background) > 28)];
    }

    private static int Diff(uint a, uint b)
    {
        int Channel(int shift) => Math.Abs((int)(a >> shift & 255) - (int)(b >> shift & 255));
        return Math.Max(Channel(16), Math.Max(Channel(8), Channel(0)));
    }

    // El ítem elegido se guarda como texto en la configuración.
    public static string Pack(uint[] item) =>
        Convert.ToBase64String([.. item.SelectMany(p => (byte[])[(byte)(p >> 16), (byte)(p >> 8), (byte)p])]);

    public static uint[]? Unpack(string text)
    {
        var bytes = new byte[ItemPixels * 3];
        if (!Convert.TryFromBase64String(text, bytes, out int n) || n != bytes.Length) return null;
        return [.. Enumerable.Range(0, ItemPixels).Select(i => (uint)(bytes[i * 3] << 16 | bytes[i * 3 + 1] << 8 | bytes[i * 3 + 2]))];
    }
}
