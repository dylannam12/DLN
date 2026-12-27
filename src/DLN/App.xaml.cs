using System.Diagnostics;
using System.Runtime;
using System.Windows;
using DLN.Core;

namespace DLN;

public partial class App : Application
{
    private Mutex? _single;
    private ClickEngine? _engine;
    private ClickSound? _sound;
    private Hotkeys? _hotkeys;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _single = new Mutex(true, "DLN.Autoclicker", out bool first);
        if (!first)
        {
            MessageBox.Show("DLN ya está abierto.", "DLN", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; // evita pausas que se notarían en el mouse
        using (var me = Process.GetCurrentProcess()) me.PriorityClass = ProcessPriorityClass.AboveNormal;

        if (!MouseHook.Start())
        {
            MessageBox.Show("Windows no dejó leer el botón del mouse, así que DLN no puede funcionar.\n" +
                            "Reiniciá la PC y probá de nuevo.", "DLN", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        var settings = Settings.Load();
        _sound = new ClickSound();
        _engine = new ClickEngine { Clicked = _sound.Press, Released = _sound.Release };
        _hotkeys = new Hotkeys();
        MainWindow = new MainWindow(new Session(settings, _engine), _engine, _sound, _hotkeys);
        MainWindow.Show();
        _hotkeys.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Primero se frenan los clics y recién después se suelta el hook.
        _hotkeys?.Dispose();
        _engine?.Dispose();
        MouseHook.Stop();
        _sound?.Dispose();
        base.OnExit(e);
    }
}
