using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DLN.Core;

/// <summary>
/// La Splash de curación como la dibuja el resource pack que está puesto. Solo lee archivos de la carpeta
/// de Minecraft: la lista de packs de options.txt y las dos imágenes de la poción.
/// </summary>
internal sealed record PackItem(uint[] Pixels, string Pack)
{
    public const uint HealingColor = 0xF82423;
    private const string Items = "assets/minecraft/textures/items/";
    private static readonly Lock Gate = new();
    private static (string key, PackItem? item) _cache = ("", null);

    /// <summary>Lo vuelve a leer solo si cambió el pack. Null si no se pudo leer.</summary>
    public static PackItem? Current(string? folder = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
        lock (Gate)
        {
            try
            {
                var sources = Sources(folder);
                string key = string.Join("|", sources.Select(s => s + File.GetLastWriteTimeUtc(s).Ticks));
                if (key != _cache.key) _cache = (key, Load(sources, HealingColor));
                return _cache.item;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { return null; }
        }
    }

    /// <summary>De mayor a menor prioridad: los packs puestos y al final el juego original.</summary>
    private static List<string> Sources(string folder)
    {
        var list = new List<string>();
        string options = Path.Combine(folder, "options.txt");
        if (File.Exists(options))
        {
            byte[] raw;
            using (var file = new FileStream(options, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var copy = new MemoryStream()) { file.CopyTo(copy); raw = copy.ToArray(); }
            string text;
            try { text = new UTF8Encoding(false, true).GetString(raw); }
            catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(raw); } // así lo guarda el juego en Windows
            string? line = text.Split('\n').FirstOrDefault(l => l.StartsWith("resourcePacks:"));
            if (line is not null)
                list.AddRange((JsonSerializer.Deserialize<string[]>(line["resourcePacks:".Length..].Trim()) ?? [])
                    .Reverse().Select(name => Path.Combine(folder, "resourcepacks", name)).Where(p => File.Exists(p) || Directory.Exists(p)));
        }
        list.AddRange(new[] { "1.7.10", "1.8.9", "1.8" }.Select(v => Path.Combine(folder, "versions", v, v + ".jar")).Where(File.Exists));
        return list;
    }

    /// <summary>Igual que el juego: el líquido teñido del color de la poción y encima la botella.</summary>
    public static PackItem? Load(IReadOnlyList<string> sources, uint color)
    {
        var (bottle, from) = Find(sources, "potion_bottle_splash.png");
        var (liquid, _) = Find(sources, "potion_overlay.png");
        if (bottle is null || liquid is null) return null;
        var item = new uint[InventoryVision.ItemPixels];
        for (int i = 0; i < item.Length; i++)
        {
            var (b, l) = (bottle[i], liquid[i]);
            double behind = l.A * (1 - b.A), alpha = b.A + behind;
            if (alpha < 0.9 || !b.Steady || !l.Steady) continue; // se ve el fondo o es una parte animada: no sirve para reconocer
            uint Mix(double top, double under, int shift) =>
                (uint)Math.Clamp(Math.Round((top * b.A + under * (color >> shift & 255) / 255 * behind) / alpha), 0, 255) << shift;
            item[i] = (behind > 0.4 ? InventoryVision.Liquid : InventoryVision.Solid) | Mix(b.R, l.R, 16) | Mix(b.G, l.G, 8) | Mix(b.B, l.B, 0);
        }
        return item.Count(p => p != 0) < 20 ? null : new PackItem(item, Path.GetFileNameWithoutExtension(from));
    }

    private readonly record struct Texel(double R, double G, double B, double A, bool Steady);

    private static (Texel[]? image, string from) Find(IReadOnlyList<string> sources, string name)
    {
        foreach (string source in sources)
        {
            try
            {
                if (Directory.Exists(source))
                {
                    string path = Path.Combine(source, Items.Replace('/', Path.DirectorySeparatorChar), name);
                    if (File.Exists(path)) return (Shrink(File.ReadAllBytes(path)), source);
                    continue;
                }
                using var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                if (zip.GetEntry(Items + name) is not { Length: < 16 << 20 } entry) continue;
                using var stream = entry.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                return (Shrink(copy.ToArray()), source);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or FileFormatException or ArgumentException) { }
        }
        return (null, "");
    }

    /// <summary>Pasa la imagen a 16x16, sea de la resolución que sea. Las animadas traen un cuadro debajo del otro.</summary>
    private static Texel[] Shrink(byte[] png)
    {
        var frame = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int size = image.PixelWidth, frames = Math.Max(1, image.PixelHeight / size);
        if (image.PixelHeight < size) throw new InvalidDataException();
        var px = new byte[size * image.PixelHeight * 4];
        image.CopyPixels(px, size * 4, 0);

        Texel Cell(int cell, int frameIndex)
        {
            const int side = InventoryVision.Side;
            int x0 = cell % side * size / side, x1 = Math.Max(x0 + 1, (cell % side + 1) * size / side);
            int y0 = cell / side * size / side, y1 = Math.Max(y0 + 1, (cell / side + 1) * size / side);
            double r = 0, g = 0, b = 0, a = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = ((frameIndex * size + y) * size + x) * 4;
                    double w = px[i + 3];
                    b += px[i] * w; g += px[i + 1] * w; r += px[i + 2] * w; a += w;
                }
            return a == 0 ? new Texel(0, 0, 0, 0, true) : new Texel(r / a, g / a, b / a, a / 255 / ((x1 - x0) * (y1 - y0)), true);
        }

        var result = new Texel[InventoryVision.ItemPixels];
        for (int c = 0; c < result.Length; c++)
        {
            var first = Cell(c, 0);
            bool steady = true;
            for (int f = 1; f < frames && steady; f++)
            {
                var other = Cell(c, f);
                steady = Math.Abs(other.A - first.A) < 0.1 && (first.A < 0.05 ||
                    Math.Max(Math.Abs(other.R - first.R), Math.Max(Math.Abs(other.G - first.G), Math.Abs(other.B - first.B))) < 30);
            }
            result[c] = first with { Steady = steady };
        }
        return result;
    }
}
