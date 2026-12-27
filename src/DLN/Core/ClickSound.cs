using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DLN.Core;

/// <summary>
/// Sonido de los clics. El audio queda abierto mientras está encendido, para que cada clic suene
/// enseguida, y se mezclan varias voces para que no se corten entre sí a 50 CPS.
/// </summary>
internal sealed class ClickSound : IDisposable
{
    public static readonly string[] Names = ["Mouse suave", "Mouse silencioso", "Switch mecánico", "Mi sonido", "Corsair M65", "Logitech G502"];
    public const int Custom = 3;
    private static readonly string[] Recorded = ["corsair", "g502"]; // las que siguen a "Mi sonido"

    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private volatile bool _quit, _enabled, _failed, _customFailed;
    private volatile int _kind;
    private volatile float _volume, _tone = 0.45f;
    private volatile string _customPath = "";
    private volatile Mixer? _mixer;

    /// <summary>Verdadero si no se pudo abrir la salida de audio.</summary>
    public bool Failed => _failed;
    /// <summary>Verdadero si no se pudo leer el archivo elegido en "Mi sonido".</summary>
    public bool CustomFailed => _customFailed;

    public ClickSound()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "DLN audio" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Configure(bool enabled, int kind, double volume, string customPath, double tone = 0.45)
    {
        _kind = Math.Clamp(kind, 0, Names.Length - 1);
        _volume = (float)Math.Pow(Math.Clamp(volume, 0, 1), 1.5); // el oído no es lineal
        _tone = (float)Math.Clamp(tone, 0, 1);
        if (_mixer is { } m) m.Tone = _tone;
        bool changed = _enabled != enabled || _customPath != customPath;
        _customPath = customPath;
        _enabled = enabled;
        if (changed) _wake.Set();
    }

    public void Press() { if (_enabled) _mixer?.Trigger(_kind, Part.Press, _volume); }
    public void Release() { if (_enabled) _mixer?.Trigger(_kind, Part.Release, _volume); }
    /// <summary>Aviso corto para saber, sin mirar, en qué modo quedó.</summary>
    public void Notify(Part part) { if (_enabled) _mixer?.Trigger(_kind, part, Math.Max(_volume, 0.1f)); }

    /// <summary>Abre la salida y la vuelve a abrir si cambiás de auriculares o parlantes.</summary>
    private void Run()
    {
        WasapiOut? output = null;
        string device = "", loaded = "";
        bool stopped = false;

        void Close()
        {
            _mixer = null;
            try { output?.Dispose(); } catch (Exception) { /* el dispositivo ya no existe */ }
            output = null;
        }

        while (!_quit)
        {
            if (!_enabled) Close();
            else
            {
                try
                {
                    using var list = new MMDeviceEnumerator();
                    var d = list.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    if (output is null || stopped || d.ID != device)
                    {
                        Close();
                        stopped = false;
                        device = d.ID;
                        loaded = "";
                        var mixer = new Mixer(d.AudioClient.MixFormat.SampleRate) { Tone = _tone };
                        output = new WasapiOut(d, AudioClientShareMode.Shared, true, 20);
                        output.PlaybackStopped += (_, _) => { stopped = true; _wake.Set(); };
                        output.Init(new NAudio.Wave.SampleProviders.SampleToWaveProvider(mixer));
                        output.Play();
                        _mixer = mixer;
                    }
                    _failed = false;
                }
                catch (Exception) // sin parlantes, dispositivo ocupado, etc.: se reintenta solo
                {
                    Close();
                    _failed = true;
                }

                string path = _customPath;
                if (_mixer is { } m && path != loaded)
                {
                    loaded = path;
                    try
                    {
                        m.SetCustom(path.Length == 0 ? null : LoadFile(path, m.WaveFormat.SampleRate));
                        _customFailed = false;
                    }
                    catch (Exception) { m.SetCustom(null); _customFailed = true; } // archivo borrado o no es audio
                }
            }
            _wake.WaitOne(_enabled ? 2000 : Timeout.Infinite);
        }
        Close();
    }

    /// <summary>Lee un audio, le saca el silencio del principio y deja como mucho 150 ms.</summary>
    private static float[] LoadFile(string path, int rate)
    {
        using var reader = new MediaFoundationReader(path);
        var source = reader.ToSampleProvider();
        int channels = source.WaveFormat.Channels, from = source.WaveFormat.SampleRate;
        var mono = new List<float>();
        var buffer = new float[from / 10 * channels];
        while (mono.Count < from * 5)
        {
            int n = source.Read(buffer, 0, buffer.Length);
            if (n <= 0) break;
            for (int i = 0; i + channels <= n; i += channels)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++) sum += buffer[i + c];
                mono.Add(sum / channels);
            }
        }
        float peak = mono.Count == 0 ? 0 : mono.Max(MathF.Abs);
        if (peak < 0.001f) throw new InvalidOperationException("El archivo no tiene sonido");
        int start = Math.Max(0, mono.FindIndex(x => Math.Abs(x) > peak * 0.08f) - from / 1000);
        int length = Math.Min(mono.Count - start, from * 150 / 1000);
        return ClickSynth.Finish(Resample([.. mono.Skip(start).Take(length)], (double)from / rate), 0.8f);
    }

    private static float[] Resample(float[] source, double step)
    {
        var data = new float[Math.Max(2, (int)(source.Length / step))];
        for (int i = 0; i < data.Length; i++)
        {
            double p = i * step;
            int k = (int)p;
            float a = k < source.Length ? source[k] : 0, b = k + 1 < source.Length ? source[k + 1] : 0;
            data[i] = a + (b - a) * (float)(p - k);
        }
        return data;
    }

    /// <summary>Una grabación incluida en el programa, en varias tomas de tono apenas distinto.</summary>
    private static float[][] LoadRecorded(string name, bool release, int rate)
    {
        using var stream = typeof(ClickSound).Assembly.GetManifestResourceStream($"Sonidos.{name}-{(release ? "soltar" : "apretar")}.wav")!;
        using var reader = new WaveFileReader(stream);
        var source = reader.ToSampleProvider();
        var data = new float[reader.SampleCount];
        source.Read(data, 0, data.Length);
        return [.. Enumerable.Range(0, 6).Select(i =>
            ClickSynth.Finish(Resample(data, (0.95 + 0.02 * i) * reader.WaveFormat.SampleRate / rate), release ? 0.4f : 0.75f))];
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        _thread.Join(1500);
    }

    internal enum Part { Press, Release, On, Off, Blatant }

    internal sealed class Mixer : ISampleProvider
    {
        private struct Voice { public float[]? Data; public double Pos, Step; public float Gain; }

        private const int QueueSize = 64;
        private readonly (int kind, Part part, float gain)[] _queue = new (int, Part, float)[QueueSize];
        private readonly Lock _lock = new();
        private long _written, _read;
        private readonly Voice[] _voices = new Voice[24];
        private readonly float[][][] _press, _release;
        private readonly float[] _on, _off, _blatant;
        private volatile float[]? _custom;
        private readonly Random _rng = new();
        private int _next, _last;
        private double _y1, _y2, _x1, _x2;

        /// <summary>De 0 (grave) a 1 (agudo): cuánto brillo se deja pasar, de 900 a 7200 Hz.</summary>
        public volatile float Tone = 0.45f;

        public WaveFormat WaveFormat { get; }

        public Mixer(int rate)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
            _press = [.. Enumerable.Range(0, Names.Length).Select(k => Takes(rate, k, false))];
            _release = [.. Enumerable.Range(0, Names.Length).Select(k => Takes(rate, k, true))];
            _on = ClickSynth.Tone(rate, 294, 392);
            _blatant = ClickSynth.Tone(rate, 392, 494);
            _off = ClickSynth.Tone(rate, 294, 220);
        }

        private static float[][] Takes(int rate, int kind, bool release) => kind > Custom
            ? LoadRecorded(Recorded[kind - Custom - 1], release, rate)
            : ClickSynth.Variants(rate, kind == Custom ? 0 : kind, release);

        public void SetCustom(float[]? data) => _custom = data;

        public void Trigger(int kind, Part part, float gain)
        {
            lock (_lock)
            {
                _queue[_written % QueueSize] = (kind, part, gain);
                Volatile.Write(ref _written, _written + 1);
            }
        }

        private float[]? Pick(int kind, Part part)
        {
            if (part == Part.On) return _on;
            if (part == Part.Off) return _off;
            if (part == Part.Blatant) return _blatant;
            if (kind == Custom && _custom is { } own) return part == Part.Press ? own : null;
            var set = (part == Part.Press ? _press : _release)[kind];
            // Nunca dos veces seguidas la misma toma: eso es lo que sonaba a ametralladora.
            _last = (_last + 1 + _rng.Next(set.Length - 1)) % set.Length;
            return set[_last];
        }

        public int Read(float[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            long written = Volatile.Read(ref _written);
            if (written - _read > QueueSize) _read = written - QueueSize;
            for (; _read < written; _read++)
            {
                var (kind, part, gain) = _queue[_read % QueueSize];
                bool click = part is Part.Press or Part.Release;
                if (Pick(kind, part) is not { } data) continue;
                _voices[_next] = new Voice
                {
                    Data = data,
                    Step = click ? 1 + (_rng.NextDouble() - 0.5) * 0.06 : 1, // tono +/-3 %
                    Gain = click ? gain * (0.8f + 0.2f * _rng.NextSingle()) : gain
                };
                _next = (_next + 1) % _voices.Length;
            }

            for (int v = 0; v < _voices.Length; v++)
            {
                ref var voice = ref _voices[v];
                if (voice.Data is null) continue;
                var data = voice.Data;
                for (int i = 0; i + 1 < count; i += 2)
                {
                    int p = (int)voice.Pos;
                    if (p + 1 >= data.Length) { voice.Data = null; break; }
                    float f = (float)(voice.Pos - p);
                    float s = (data[p] + (data[p + 1] - data[p]) * f) * voice.Gain;
                    buffer[offset + i] += s;
                    buffer[offset + i + 1] += s;
                    voice.Pos += voice.Step;
                }
            }

            // Filtro de tono: saca lo agudo, que es lo que molesta a muchos clics por segundo.
            double w = 2 * Math.PI * Math.Min(900 * Math.Pow(8, Tone), WaveFormat.SampleRate * 0.4) / WaveFormat.SampleRate;
            double cos = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha, b = (1 - cos) / 2 / a0;
            for (int i = offset; i + 1 < offset + count; i += 2)
            {
                double x = buffer[i], y = b * (x + 2 * _x1 + _x2) + (2 * cos * _y1 - (1 - alpha) * _y2) / a0;
                if (Math.Abs(y) < 1e-9) y = 0;
                (_x2, _x1, _y2, _y1) = (_x1, x, _y1, y);
                buffer[i] = buffer[i + 1] = (float)y;
            }

            // Solo toca los picos que se pasan; el resto sale limpio, sin distorsión.
            for (int i = offset; i < offset + count; i++)
            {
                float a = Math.Abs(buffer[i]);
                if (a > 0.8f) buffer[i] = Math.Sign(buffer[i]) * (0.8f + 0.19f * MathF.Tanh((a - 0.8f) / 0.19f));
            }
            return count;
        }
    }
}

/// <summary>
/// Clics hechos por código. Un botón real no tiene una nota: es plástico
/// que vibra en muchas frecuencias a la vez y se apaga en 1 o 2 milésimas de segundo.
/// </summary>
internal static class ClickSynth
{
    private const int Takes = 8;

    private readonly record struct Mode(double Hz, double Ms, double Gain);
    private readonly record struct Hit(double AtMs, Mode[] Modes, double NoiseHz, double NoiseMs, double NoiseGain, double Gain);

    private static readonly Hit[][] Kinds =
    [
        [ // Mouse suave: seco pero sin nota aguda; casi todo es roce y golpe
            new(0.0, [new(900, 0.9, 0.5), new(1700, 0.5, 0.4)], 1500, 0.5, 0.9, 0.4),
            new(1.4, [new(650, 1.6, 0.6), new(1150, 1.0, 0.7), new(1900, 0.6, 0.5), new(2900, 0.35, 0.25)], 1700, 1.1, 1.5, 1.0),
            new(1.5, [new(240, 3.0, 1.0)], 500, 1.5, 0.3, 0.4)
        ],
        [ // Mouse silencioso: apagado y grave
            new(0.0, [new(620, 2.6, 0.7), new(1050, 2.0, 0.7), new(1750, 1.3, 0.35)], 1300, 1.2, 1.0, 0.8),
            new(0.6, [new(190, 5.0, 1.0)], 420, 2.5, 0.4, 0.7)
        ],
        [ // Switch mecánico: "clic" y después el golpe del fondo
            new(0.0, [new(1300, 0.9, 0.6), new(2100, 0.6, 0.8), new(3200, 0.4, 0.4)], 2300, 0.7, 1.3, 0.8),
            new(4.2, [new(600, 2.2, 0.8), new(1000, 1.5, 0.7), new(1700, 0.8, 0.4)], 1200, 1.4, 1.1, 0.8),
            new(4.4, [new(230, 3.0, 1.0)], 500, 1.6, 0.3, 0.5)
        ]
    ];

    /// <summary>Varias tomas apenas distintas del mismo botón, como pasa en la realidad.</summary>
    public static float[][] Variants(int rate, int kind, bool release)
    {
        var rng = new Random(100 + kind * 10 + (release ? 1 : 0));
        return [.. Enumerable.Range(0, Takes).Select(_ => Take(rate, Kinds[kind], release, rng))];
    }

    private static float[] Take(int rate, Hit[] hits, bool release, Random rng)
    {
        double Vary(double amount) => 1 + (rng.NextDouble() * 2 - 1) * amount;
        var data = new double[rate * 26 / 1000];
        double pitch = release ? 1.08 : 1; // al soltar, el botón suena más fino y más flojo
        foreach (var hit in hits)
        {
            int at = (int)(hit.AtMs * Vary(0.15) * (release ? 0.7 : 1) / 1000 * rate);
            double gain = hit.Gain * Vary(0.12);
            foreach (var m in hit.Modes)
            {
                double w = 2 * Math.PI * m.Hz * pitch * Vary(0.04) / rate, tau = m.Ms * Vary(0.15) / 1000 * rate;
                double phase = rng.NextDouble() * 0.6, g = gain * m.Gain * Vary(0.2);
                for (int i = at; i < data.Length; i++)
                    data[i] += g * Math.Sin(w * (i - at) + phase) * Math.Exp(-(i - at) / tau) * Attack(i - at, rate);
            }
            // Ruido corto filtrado: el "roce" del contacto
            double nw = 2 * Math.PI * Math.Min(hit.NoiseHz * pitch, rate * 0.4) / rate, alpha = Math.Sin(nw) / 1.6;
            double b0 = alpha / (1 + alpha), a1 = -2 * Math.Cos(nw) / (1 + alpha), a2 = (1 - alpha) / (1 + alpha);
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0, ntau = hit.NoiseMs / 1000 * rate;
            for (int i = at; i < data.Length; i++)
            {
                double x = (rng.NextDouble() * 2 - 1) * Math.Exp(-(i - at) / ntau);
                double y = b0 * (x - x2) - a1 * y1 - a2 * y2;
                (x2, x1, y2, y1) = (x1, x, y1, y);
                data[i] += y * gain * hit.NoiseGain;
            }
        }
        return Finish([.. data.Select(x => (float)x)], release ? 0.36f : 0.75f);
    }

    private static double Attack(int i, int rate) => Math.Min(1, i / (0.00012 * rate));

    /// <summary>Dos notas cortas y suaves: suben al encender, bajan al apagar.</summary>
    public static float[] Tone(int rate, double first, double second)
    {
        var data = new float[rate * 150 / 1000];
        for (int n = 0; n < 2; n++)
            for (int i = n * data.Length / 2; i < data.Length; i++)
            {
                double t = (i - n * data.Length / 2) / (double)rate;
                data[i] += (float)(Math.Sin(2 * Math.PI * (n == 0 ? first : second) * t) * Math.Min(1, t / 0.004) * Math.Exp(-t * 38));
            }
        return Finish(data, 0.5f);
    }

    /// <summary>Ajusta el volumen y hace que termine en cero, sin chasquido.</summary>
    public static float[] Finish(float[] data, float level)
    {
        float peak = Math.Max(1e-6f, data.Max(MathF.Abs));
        int fade = Math.Max(1, data.Length / 5);
        for (int i = 0; i < data.Length; i++)
            data[i] *= level / peak * Math.Min(1f, (data.Length - 1 - i) / (float)fade);
        return data;
    }
}
