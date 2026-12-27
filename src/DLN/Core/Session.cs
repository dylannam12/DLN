namespace DLN.Core;

/// <summary>Une la configuración con el estado (encendido, pausa, blatant) y se lo pasa al motor.</summary>
internal sealed class Session(Settings settings, ClickEngine engine)
{
    public Settings Settings { get; } = settings;
    public bool Enabled { get; private set; }
    public bool Paused { get; private set; }
    public bool Blatant { get; private set; }
    public bool Emergency { get; private set; }
    public nint Target { get; private set; }

    private readonly Lock _lock = new();
    private bool _normalBefore;

    public void Do(HotkeyAction action)
    {
        lock (_lock)
        {
            switch (action)
            {
                case HotkeyAction.Toggle: Enabled = !Enabled; Paused = Blatant = Emergency = false; break; // prende siempre en normal
                case HotkeyAction.Pause: if (Enabled) Paused = !Paused; break;
                case HotkeyAction.Blatant: SwitchBlatant(); break;
                case HotkeyAction.Emergency: Enabled = Paused = Blatant = false; Emergency = true; break;
            }
            Apply();
        }
    }

    /// <summary>Normal y blatant son modos separados: hay uno solo a la vez. Al salir de blatant queda como estaba antes.</summary>
    private void SwitchBlatant()
    {
        if (Emergency) return;
        if (!Blatant)
        {
            _normalBefore = Enabled;
            Enabled = Blatant = true;
            return;
        }
        Blatant = false;
        Enabled = _normalBefore;
        if (!Enabled) Paused = false;
    }

    public void SetTarget(nint hwnd)
    {
        lock (_lock) { Target = hwnd; Apply(); }
    }

    /// <summary>Pasa los valores actuales al motor. Los normales nunca se pisan con los de blatant.</summary>
    public void Refresh()
    {
        lock (_lock) Apply();
    }

    private void Apply()
    {
        var s = Settings;
        double min = s.MinCps, max = s.MaxCps;
        if (Blatant)
        {
            min = Math.Max(Settings.BlatantFloor, s.BlatantCps - 0.5);
            max = Math.Min(Settings.BlatantCap, s.BlatantCps + 0.5);
        }
        engine.Configure(new EngineConfig
        {
            Enabled = Enabled, Paused = Paused, MinCps = min, MaxCps = max, StrictCap = !Blatant, Rhythm = s.Rhythm,
            Target = Emergency ? 0 : Target, // la emergencia corta todo en el acto
            Refill = s.Refill,
            Jitter = s.Jitter, JitterX = s.JitterX, JitterY = s.JitterY
        });
    }
}
