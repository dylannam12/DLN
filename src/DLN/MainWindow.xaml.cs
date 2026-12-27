using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DLN.Core;

namespace DLN;

public partial class MainWindow : Window
{
    private const string KeysHelp = "Tocá un botón y después la tecla nueva. También sirven los botones laterales del mouse. Esc cancela.";
    private static readonly string[] KeyLabels = ["Encender / apagar", "Pausar para picar", "Modo blatant", "Detener todo", "Inventario de Minecraft", "Auto refill"];

    private readonly Session _session;
    private readonly Settings _s;
    private readonly ClickEngine _engine;
    private readonly ClickSound _sound;
    private readonly Hotkeys _hotkeys;
    private readonly Refiller _refiller;
    private string _refillNote = "";
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _saver = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _finder = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Button[] _keyButtons = new Button[Hotkeys.Count];
    private readonly bool _ready;
    private bool _fillingWindows, _previewing;
    private int _capturing = -1;

    internal MainWindow(Session session, ClickEngine engine, ClickSound sound, Hotkeys hotkeys)
    {
        _session = session;
        _s = session.Settings;
        _engine = engine;
        _sound = sound;
        _hotkeys = hotkeys;
        InitializeComponent();
        _refiller = new Refiller(session);
        _refiller.Finished += (text, ok) =>
        {
            sound.Notify(ok ? ClickSound.Part.On : ClickSound.Part.Off);
            Dispatcher.BeginInvoke(() => Note(text));
        };
        _refiller.Skipped += text => Dispatcher.BeginInvoke(() => Note(text));
        _refiller.Learned += item => Dispatcher.BeginInvoke(() =>
        {
            _s.OtherItem = InventoryVision.Pack(item);
            Changed();
            ShowRefill();
        });

        (CpsRange.Minimum, CpsRange.Maximum) = (Settings.NormalFloor, Settings.NormalCap);
        CpsRange.Set(_s.MinCps, _s.MaxCps);
        CpsRange.Changed += () =>
        {
            (_s.MinCps, _s.MaxCps) = (CpsRange.Low, CpsRange.High);
            Changed();
            ShowState();
        };
        VersionText.Text = typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        SetRange(BlatantSlider, Settings.BlatantFloor, Settings.BlatantCap, _s.BlatantCps);
        SetRange(JitterXSlider, 0, Settings.JitterCap, _s.JitterX);
        SetRange(JitterYSlider, 0, Settings.JitterCap, _s.JitterY);
        VolumeSlider.Value = Math.Round(_s.Volume * 100);
        ToneSlider.Value = Math.Round(_s.Tone * 100);
        SoundSwitch.IsChecked = _s.Sound;
        JitterSwitch.IsChecked = _s.Jitter;
        AutoOnSwitch.IsChecked = _s.AutoOn;
        AutoRefillSwitch.IsChecked = _s.AutoRefill;
        RhythmSteady.IsChecked = _s.Rhythm == Rhythm.Steady;
        RhythmSteps.IsChecked = _s.Rhythm == Rhythm.Steps;
        RhythmWave.IsChecked = _s.Rhythm == Rhythm.Wave;
        RefillSwitch.IsChecked = _s.Refill;
        KeysHint.Text = KeysHelp;
        BuildSounds();
        BuildKeys();
        _ready = true;

        _saver.Tick += (_, _) => { _saver.Stop(); _s.Save(); };
        _tick.Tick += (_, _) => ShowLive();
        _finder.Tick += (_, _) => FollowGame();
        hotkeys.SetKeys(_s.Keys);
        hotkeys.Pressed += a =>
        {
            if (a == HotkeyAction.Refill) { _refiller.Trigger(); return; }
            Act(a); // en el acto, sin esperar a la ventana
            Dispatcher.BeginInvoke(ShowState);
        };
        hotkeys.LongReleased += a =>
        {
            // Mantener la tecla de pausa: pausa solo mientras está apretada.
            if (a != HotkeyAction.Pause || !_session.Paused) return;
            Act(a);
            Dispatcher.BeginInvoke(ShowState);
        };

        if (_s.AutoOn) _session.Do(HotkeyAction.Toggle);
        Changed(save: false);
        FillWindows();
        ShowState();
        _tick.Start();
        _finder.Start();
    }

    private static void SetRange(Slider s, double min, double max, double value)
    {
        s.Minimum = min;
        s.Maximum = max;
        s.Value = value;
    }

    private void OnMinimize(object o, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnClose(object o, RoutedEventArgs e) => Close();

    private void OnTab(object o, RoutedEventArgs e)
    {
        if (PageSetup is null) return; // la ventana todavía se está armando
        PageClicks.Visibility = Show(TabClicks.IsChecked == true);
        PageRefill.Visibility = Show(TabRefill.IsChecked == true);
        if (TabRefill.IsChecked == true && _refiller is not null) ShowRefill();
        PageSound.Visibility = Show(TabSound.IsChecked == true);
        PageJitter.Visibility = Show(TabJitter.IsChecked == true);
        PageSetup.Visibility = Show(TabSetup.IsChecked == true);
    }

    private static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

    // ---------- Estado ----------

    private Brush Res(string key) => (Brush)FindResource(key);

    private void Changed(bool save = true)
    {
        RangeText.Text = $"{_s.MinCps:0.#} – {_s.MaxCps:0.#} CPS";
        BlatantValue.Text = $"{_s.BlatantCps:0} CPS";
        ToneText.Text = _s.Tone < 0.3 ? "Grave" : _s.Tone <= 0.6 ? "Medio" : "Agudo";
        VolumeText.Text = $"{_s.Volume * 100:0} %";
        JitterXText.Text = _s.JitterX.ToString("0");
        JitterYText.Text = _s.JitterY.ToString("0");
        RhythmHint.Text = _s.Rhythm switch
        {
            Rhythm.Steady => $"Siempre igual: {(_s.MinCps + _s.MaxCps) / 2:0.##} CPS fijos, el punto medio.",
            Rhythm.Steps => "Velocidad fija que cambia cada medio segundo o un segundo.",
            _ => "Sube y baja de a poco todo el tiempo dentro del rango."
        };
        CustomPanel.Visibility = Show(_s.SoundKind == ClickSound.Custom);
        ShowTitle();
        _session.Refresh();
        _sound.Configure(_s.Sound, _s.SoundKind, _s.Volume, _s.CustomSound, _s.Tone);
        if (save) { _saver.Stop(); _saver.Start(); }
    }

    private void ShowTitle()
    {
        bool b = _session.Blatant;
        BlatantBadge.Visibility = Show(b);
        BlatantText.Text = $"⚠  Blatant: {_s.BlatantCps:0} CPS";
        Frame.BorderBrush = Res(b ? "Danger" : "Line");
    }

    private void ShowState()
    {
        bool on = _session.Enabled, active = on && !_session.Paused;
        PowerText.Text = !on ? "Apagado" : _session.Paused ? "En pausa" : _session.Blatant ? "Blatant" : "Encendido";
        ShowPearl(on, active, _session.Blatant);

        EmergencyButton.Content = $"Detener todo  ·  {KeyName(_s.Keys[3])}";
        BlatantHint.Text = _session.Blatant ? "Usalo solo donde esté permitido." : "Reemplaza al modo normal mientras está activo.";
        NormalPanel.Opacity = _session.Blatant ? 0.45 : 1;
        BlatantSwitch.IsChecked = _session.Blatant;
        BlatantPanel.BorderBrush = Res(_session.Blatant ? "Danger" : "Line");
        ShowTitle();
        ShowRefill();
        ShowKeys();
        ShowLive();
    }

    private bool? _spinning;

    private static Color Hex(string s) => (Color)ColorConverter.ConvertFromString(s);

    /// <summary>El enderman: gris y con los ojos casi cerrados apagado, violeta encendido, rojo en blatant, a medias en pausa.</summary>
    private void ShowPearl(bool on, bool active, bool blatant)
    {
        // Perla (3), partículas, ojos, fondo (2) y halo
        string[] c = !on ? ["#8C859A", "#4A4456", "#1E1A26", "#5A5468", "#5C5470", "#2B2833", "#1B1A21", "#14FFFFFF"]
            : !active ? ["#B9A6D6", "#5F4591", "#241345", "#7B66A8", "#8E6BC2", "#3A2C5E", "#1F1A2E", "#208A5CFF"]
            : blatant ? ["#FFC2CB", "#EA3553", "#4A0818", "#FFA3B0", "#FF6F84", "#A01F3A", "#3A0D1C", "#60FF6A80"]
            : ["#F0D9FF", "#9A4DFF", "#2F0B70", "#DDBDFF", "#D59BFF", "#6B35D9", "#2A1163", "#70B98CFF"];
        var time = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        void Tint(GradientStop s, string to) => s.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Hex(to), time));
        Tint(Pearl1, c[0]);
        Tint(Pearl2, c[1]);
        Tint(Pearl3, c[2]);
        Tint(Hero1, c[5]);
        Tint(Hero2, c[6]);
        Tint(Halo, c[7]);
        Particles.Fill = new SolidColorBrush(Hex(c[3]));
        EyeFill.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Hex(c[4]), time));
        Glow.Color = EyeGlow.Color = Hex(blatant ? "#FF5A70" : "#C08BFF");
        var light = new DoubleAnimation(active ? 1 : 0, time);
        Glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, light);
        EyeGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, light);
        Pupils.BeginAnimation(OpacityProperty, light);
        EyesOpen.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(active ? 1 : on ? 0.6 : 0.3, time) { EasingFunction = ease });
        Spin();
    }

    /// <summary>Las partículas solo giran con DLN encendido y a la vista; mientras jugás no gastan nada.</summary>
    private void Spin()
    {
        bool spin = IsActive && WindowState != WindowState.Minimized && _session.Enabled && !_session.Paused;
        if (spin == _spinning) return;
        _spinning = spin;
        double from = Orbit.Angle % 360;
        Orbit.BeginAnimation(RotateTransform.AngleProperty, null);
        Orbit.Angle = from;
        if (!spin) return;
        var turn = new DoubleAnimation(from, from + 360, TimeSpan.FromSeconds(24)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(turn, 30);
        Orbit.BeginAnimation(RotateTransform.AngleProperty, turn);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Spin();
    }

    private void ShowLive()
    {
        if (WindowState == WindowState.Minimized) return;
        CpsText.Text = MouseHook.MeasureCps().ToString("0.0");
        (string text, string color) = _session switch
        {
            { Target: 0 } => ("Abrí Minecraft: lo detecto solo", "Danger"),
            { Emergency: true } => ("Todo detenido", "Danger"),
            { Enabled: false } => ("Tocá la perla para encender", "Muted"),
            { Paused: true } => ("Podés picar bloques", "Muted"),
            _ => _engine.Status switch
            {
                EngineStatus.Clicking => ("Haciendo clic", "Text"),
                EngineStatus.CursorVisible => ("Esperando: el cursor está visible", "Muted"),
                _ => ("Mantené el clic en el juego", "Text")
            }
        };
        StatusText.Text = text;
        StatusText.Foreground = Res(color);
        SoundHint.Visibility = Show(_s.Sound && _sound.Failed);
        CustomText.Text = _s.CustomSound.Length == 0 ? "Elegí un clic grabado por vos (wav, mp3 o m4a)."
            : _sound.CustomFailed ? "No pude leer ese archivo. Elegí otro."
            : Path.GetFileName(_s.CustomSound);
    }

    /// <summary>Hace la acción y avisa con un sonido corto en qué modo quedó.</summary>
    private void Act(HotkeyAction a)
    {
        ClickSound.Part Mode() => !_session.Enabled || _session.Paused ? ClickSound.Part.Off
            : _session.Blatant ? ClickSound.Part.Blatant : ClickSound.Part.On;
        var before = Mode();
        _session.Do(a);
        if (Mode() != before) _sound.Notify(Mode());
    }

    private void Do(HotkeyAction a)
    {
        Act(a);
        ShowState();
    }

    private void OnToggle(object o, RoutedEventArgs e) => Do(HotkeyAction.Toggle);
    private void OnBlatant(object o, RoutedEventArgs e) => Do(HotkeyAction.Blatant);
    private void OnEmergency(object o, RoutedEventArgs e) => Do(HotkeyAction.Emergency);
    private void OnRhythm(object o, RoutedEventArgs e)
    {
        _s.Rhythm = RhythmSteps.IsChecked == true ? Rhythm.Steps : RhythmWave.IsChecked == true ? Rhythm.Wave : Rhythm.Steady;
        Changed();
    }

    private void OnRefill(object o, RoutedEventArgs e)
    {
        _s.Refill = RefillSwitch.IsChecked == true;
        Changed();
    }

    private void OnAutoOn(object o, RoutedEventArgs e) { _s.AutoOn = AutoOnSwitch.IsChecked == true; Changed(); }

    // ---------- Ventana del juego ----------

    private void FillWindows()
    {
        _fillingWindows = true;
        var list = GameWindows.List(ShowAll.IsChecked == true);
        WindowBox.ItemsSource = list;
        WindowBox.SelectedItem = list.FirstOrDefault(w => w.Handle == _session.Target);
        _fillingWindows = false;
        if (_session.Target == 0) FollowGame();
        ShowWindowHint();
    }

    private void ShowWindowHint() => WindowHint.Text = _session.Target != 0
        ? "DLN solo hace clic dentro de esta ventana."
        : WindowBox.Items.Count == 0 ? "Abrí Minecraft y aparece solo." : "Elegí tu Minecraft en la lista.";

    /// <summary>Si cerraste el juego, lo olvida; si lo volviste a abrir, lo encuentra solo.</summary>
    private void FollowGame()
    {
        if (_session.Target != 0)
        {
            if (Native.IsWindow(_session.Target)) return;
            _session.SetTarget(0);
            if (!WindowBox.IsDropDownOpen) FillWindows();
            return;
        }
        if (WindowBox.IsDropDownOpen) return;
        var w = GameWindows.FindAgain(_s.GameProcess, _s.GameClass, _s.GameTitle);
        if (w is null) return;
        _session.SetTarget(w.Handle);
        FillWindows();
    }

    private void OnWindowListOpened(object? o, EventArgs e) => FillWindows();
    private void OnRefreshWindows(object o, RoutedEventArgs e) => FillWindows();

    private void OnWindowChosen(object o, SelectionChangedEventArgs e)
    {
        if (_fillingWindows || WindowBox.SelectedItem is not GameWindow w) return;
        _session.SetTarget(w.Handle);
        (_s.GameProcess, _s.GameClass, _s.GameTitle) = (w.Process, w.Class, w.Title);
        ShowWindowHint();
        Changed();
    }

    // ---------- Ajustes ----------

    private void OnBlatantCps(object o, RoutedPropertyChangedEventArgs<double> e) { if (_ready) { _s.BlatantCps = e.NewValue; Changed(); } }
    private void OnJitterX(object o, RoutedPropertyChangedEventArgs<double> e) { if (_ready) { _s.JitterX = e.NewValue; Changed(); } }
    private void OnJitterY(object o, RoutedPropertyChangedEventArgs<double> e) { if (_ready) { _s.JitterY = e.NewValue; Changed(); } }
    private void OnJitter(object o, RoutedEventArgs e) { _s.Jitter = JitterSwitch.IsChecked == true; Changed(); }

    // ---------- Auto refill ----------

    /// <summary>El último resultado queda a la vista, con la hora, aunque cambies de pestaña.</summary>
    private void Note(string text)
    {
        _refillNote = $"{DateTime.Now:HH:mm:ss}  {text}";
        ShowRefill();
    }

    private void ShowRefill()
    {
        string key = KeyName(_s.Keys[(int)HotkeyAction.Refill]);
        var item = InventoryVision.Unpack(_s.OtherItem);
        RefillInfo.Text = $"En el juego, tocá {key}: baja el ítem del inventario a los huecos vacíos de la barra. Anda con el clicker prendido o apagado.";
        var pack = item is null ? PackItem.Current() : null;
        ItemNone.Visibility = Show(item is null && pack is null);
        ItemImage.Source = (item ?? pack?.Pixels) is not { } pixels ? null : System.Windows.Media.Imaging.BitmapSource.Create(
            InventoryVision.Side, InventoryVision.Side, 96, 96, item is null ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, pixels, InventoryVision.Side * 4);
        ItemText.Text = _refiller.Learning ? $"En Minecraft, abrí el inventario, poné el mouse sobre el ítem y tocá {key}."
            : item is not null ? "Elegiste este ítem. Si cambiás de resource pack, elegilo de nuevo."
            : pack is not null ? "Splash de curación. Se actualiza sola cuando cambiás de resource pack."
            : "No pude leer la poción de tu resource pack. Elegila en el juego.";
        RefillResult.Text = _refillNote;
        RefillResult.Visibility = Show(_refillNote.Length > 0);
        ResetItem.Visibility = Show(item is not null && !_refiller.Learning);
        LearnButton.Content = _refiller.Learning ? "Cancelar" : "Elegir otro ítem";
    }

    private void OnResetItem(object o, RoutedEventArgs e)
    {
        _s.OtherItem = "";
        _refillNote = "";
        Changed();
        ShowRefill();
    }
    private void OnLearn(object o, RoutedEventArgs e)
    {
        _refiller.Learning = !_refiller.Learning;
        _refillNote = "";
        ShowRefill();
    }

    private void OnAutoRefill(object o, RoutedEventArgs e) { _s.AutoRefill = AutoRefillSwitch.IsChecked == true; Changed(); }

    // ---------- Sonido ----------

    private void BuildSounds()
    {
        foreach (int kind in (int[])[0, 1, 2, 4, 5, ClickSound.Custom])
        {
            var tile = new RadioButton
            {
                Content = ClickSound.Names[kind], GroupName = "Sonido", Style = (Style)FindResource("Tile"), IsChecked = kind == _s.SoundKind
            };
            tile.Click += (_, _) => { _s.SoundKind = kind; Changed(); Preview(); };
            SoundTiles.Children.Add(tile);
        }
    }

    private void OnVolume(object o, RoutedPropertyChangedEventArgs<double> e) { if (_ready) { _s.Volume = e.NewValue / 100; Changed(); } }
    private void OnTone(object o, RoutedPropertyChangedEventArgs<double> e) { if (_ready) { _s.Tone = e.NewValue / 100; Changed(); } }
    private void OnSound(object o, RoutedEventArgs e) { _s.Sound = SoundSwitch.IsChecked == true; Changed(); }
    private void OnSoundTest(object o, RoutedEventArgs e) => Preview();

    private void OnPickSound(object o, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Elegí el sonido de un clic", Filter = "Audio (wav, mp3, m4a)|*.wav;*.mp3;*.m4a"
        };
        if (d.ShowDialog(this) != true) return;
        _s.CustomSound = d.FileName;
        Changed();
        Preview();
    }

    /// <summary>Un segundo de clics seguidos, que es como se escucha en el juego.</summary>
    private async void Preview()
    {
        if (_previewing) return;
        _previewing = true;
        if (!_s.Sound) { SoundSwitch.IsChecked = true; _s.Sound = true; Changed(); }
        await Task.Delay(150); // tiempo para abrir el audio o cargar el archivo
        for (int i = 0; i < 20; i++)
        {
            _sound.Press();
            await Task.Delay(23);
            _sound.Release();
            await Task.Delay(23);
        }
        _previewing = false;
    }

    // ---------- Teclas ----------

    private void BuildKeys()
    {
        for (int i = 0; i < Hotkeys.Count; i++)
        {
            int index = i;
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(new TextBlock { Text = KeyLabels[i] });
            var b = new Button { MinWidth = 110, Style = (Style)FindResource("Chip"), Margin = new Thickness(), HorizontalAlignment = HorizontalAlignment.Right };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Tecla para {KeyLabels[i]}");
            b.Click += (_, _) => BeginCapture(index);
            row.Children.Add(b);
            KeysPanel.Children.Add(row);
            _keyButtons[i] = b;
        }
        ShowKeys();
    }

    /// <summary>Las teclas que se ven fuera de Ajustes; su Tag dice cuál es.</summary>
    private void OnChip(object o, RoutedEventArgs e) => BeginCapture(int.Parse((string)((Button)o).Tag));

    private void ShowKeys()
    {
        string Label(int i) => i == _capturing ? "Apretá una tecla…" : KeyName(_s.Keys[i]);
        for (int i = 0; i < Hotkeys.Count; i++) _keyButtons[i].Content = Label(i);
        foreach (var chip in new[] { PowerKey, ChipPause, ChipBlatant, ChipInventory, ChipRefill }) chip.Content = Label(int.Parse((string)chip.Tag));
    }

    private void BeginCapture(int index)
    {
        _capturing = index;
        _hotkeys.Suspended = true;
        KeysHint.Text = KeysHelp;
        ShowKeys();
    }

    private void EndCapture(string? message = null)
    {
        _capturing = -1;
        _hotkeys.Suspended = false;
        KeysHint.Text = message ?? KeysHelp;
        ShowKeys();
    }

    private void Assign(int vk)
    {
        int other = Array.IndexOf(_s.Keys, vk);
        if (other >= 0 && other != _capturing)
        {
            EndCapture($"{KeyName(vk)} ya se usa para \"{KeyLabels[other]}\". Elegí otra.");
            TabSetup.IsChecked = true; // ahí se lee el aviso
            return;
        }
        var keys = (int[])_s.Keys.Clone();
        keys[_capturing] = vk;
        _s.Keys = keys;
        _hotkeys.SetKeys(keys);
        EndCapture();
        Changed();
        ShowState();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_capturing >= 0)
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (key == Key.Escape) EndCapture();
            else if (vk > 2) Assign(vk);
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (_capturing >= 0 && e.ChangedButton is not (MouseButton.Left or MouseButton.Right))
        {
            e.Handled = true;
            Assign(e.ChangedButton switch { MouseButton.Middle => 4, MouseButton.XButton1 => 5, _ => 6 });
        }
        base.OnPreviewMouseDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        if (_capturing >= 0) EndCapture();
        base.OnDeactivated(e);
        Spin();
    }

    private static string KeyName(int vk) => vk switch
    {
        4 => "Rueda del mouse",
        5 => "Botón lateral 1",
        6 => "Botón lateral 2",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        _ => KeyInterop.KeyFromVirtualKey(vk).ToString()
    };

    protected override void OnClosing(CancelEventArgs e)
    {
        _tick.Stop();
        _finder.Stop();
        _saver.Stop();
        _session.Do(HotkeyAction.Emergency);
        _refiller.Stop();
        _s.Save();
        base.OnClosing(e);
    }
}
