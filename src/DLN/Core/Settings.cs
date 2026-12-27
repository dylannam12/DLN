using System.IO;
using System.Text.Json;

namespace DLN.Core;

/// <summary>Configuración guardada en %APPDATA%\DLN\config.json. Blatant y encendido no se guardan a propósito.</summary>
internal sealed class Settings
{
    public const double NormalFloor = 5, NormalCap = 22, BlatantFloor = 23, BlatantCap = 50, JitterCap = 10;

    public double MinCps { get; set; } = 20;
    public double MaxCps { get; set; } = 22;
    public Rhythm Rhythm { get; set; } = Rhythm.Steady;
    public double BlatantCps { get; set; } = 30;
    public bool Sound { get; set; } = true;
    public int SoundKind { get; set; }
    public double Volume { get; set; } = 0.4;
    /// <summary>De 0 (grave) a 1 (agudo).</summary>
    public double Tone { get; set; } = 0.45;
    public string CustomSound { get; set; } = "";
    /// <summary>Encender DLN solo, apenas se abre.</summary>
    public bool AutoOn { get; set; }
    /// <summary>Hacer clic también con el inventario abierto.</summary>
    public bool Refill { get; set; } = true;
    /// <summary>Pasar el ítem elegido a la barra al tocar su tecla.</summary>
    public bool AutoRefill { get; set; } = true;
    /// <summary>Un ítem elegido en el juego (ver InventoryVision.Pack). Vacío: la Splash de curación del resource pack puesto.</summary>
    public string OtherItem { get; set; } = "";
    public bool Jitter { get; set; }
    public double JitterX { get; set; } = 3;
    public double JitterY { get; set; } = 2;
    public string GameProcess { get; set; } = "";
    public string GameClass { get; set; } = "";
    public string GameTitle { get; set; } = "";
    /// <summary>Encender/apagar, pausar, blatant, emergencia, inventario del juego y auto refill (códigos de tecla de Windows).</summary>
    public int[] Keys { get; set; } = DefaultKeys();

    private static int[] DefaultKeys() => [0x75, 0x76, 0x77, 0x7B, 0x45, 0x56]; // F6, F7, F8, F12, E, V

    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DLN");
    private static readonly string FilePath = Path.Combine(Folder, "config.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { s = new(); }
        s.Normalize();
        return s;
    }

    /// <summary>Deja todo dentro de los límites aunque alguien edite el archivo a mano.</summary>
    public void Normalize()
    {
        MaxCps = Math.Clamp(MaxCps, NormalFloor, NormalCap);
        MinCps = Math.Clamp(MinCps, NormalFloor, MaxCps);
        if (!Enum.IsDefined(Rhythm)) Rhythm = Rhythm.Steady;
        BlatantCps = Math.Clamp(BlatantCps, BlatantFloor, BlatantCap);
        SoundKind = Math.Clamp(SoundKind, 0, ClickSound.Names.Length - 1);
        Volume = Math.Clamp(Volume, 0, 1);
        Tone = Math.Clamp(Tone, 0, 1);
        JitterX = Math.Clamp(JitterX, 0, JitterCap);
        JitterY = Math.Clamp(JitterY, 0, JitterCap);
        CustomSound ??= "";
        OtherItem ??= "";
        GameProcess ??= "";
        GameClass ??= "";
        GameTitle ??= "";
        if (Keys is { Length: 4 }) Keys = [.. Keys, 0x45]; // configuración de la 1.1, sin la tecla de inventario
        if (Keys is { Length: 5 }) Keys = [.. Keys, new[] { 0x56, 0x52, 0x47, 0x48, 0x4A, 0x4B, 0x4C }.First(k => !Keys.Contains(k))]; // de la 1.3, sin la de refill
        if (Keys is not { Length: Hotkeys.Count } || Keys.Any(k => k is <= 2 or > 254) || Keys.Distinct().Count() != Hotkeys.Count)
            Keys = DefaultKeys();
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, FilePath, true); // nunca deja un archivo a medio escribir
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
