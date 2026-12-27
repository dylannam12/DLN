namespace DLN.Core;

/// <summary>Valor entre -1 y 1 que cambia de a poco, sin saltos.</summary>
internal sealed class SmoothNoise(Random rng, double minSeconds, double maxSeconds)
{
    private double _from, _to, _start, _length;

    public double At(double t)
    {
        if (_length == 0 || t >= _start + _length)
        {
            _from = _length == 0 ? rng.NextDouble() * 2 - 1 : _to;
            _to = rng.NextDouble() * 2 - 1;
            _start = t;
            _length = minSeconds + rng.NextDouble() * (maxSeconds - minSeconds);
        }
        double k = (1 - Math.Cos(Math.PI * (t - _start) / _length)) / 2;
        return _from + (_to - _from) * k;
    }
}

/// <summary>Cómo se reparten los clics dentro del rango elegido.</summary>
internal enum Rhythm
{
    /// <summary>Siempre la misma velocidad, el punto medio del rango.</summary>
    Steady,
    /// <summary>Una velocidad fija que cambia cada medio segundo o un segundo.</summary>
    Steps,
    /// <summary>Sube y baja de a poco, sin parar.</summary>
    Wave
}

/// <summary>Decide los CPS de cada clic según el ritmo elegido.</summary>
internal sealed class Pace(Random rng)
{
    private readonly SmoothNoise _wave = new(rng, 0.7, 1.8);
    private double _step, _nextStep;

    public double Cps(Rhythm rhythm, double min, double max, double t)
    {
        double mid = (min + max) / 2, half = (max - min) / 2;
        switch (rhythm)
        {
            case Rhythm.Steps:
                if (t >= _nextStep)
                {
                    _step = rng.NextDouble() * 2 - 1;
                    _nextStep = t + 0.5 + rng.NextDouble() * 0.5;
                }
                return mid + half * _step;
            case Rhythm.Wave:
                return Math.Clamp(mid + half * (_wave.At(t) + (rng.NextDouble() - 0.5) * 0.3), min, max);
            default:
                return mid;
        }
    }
}

/// <summary>
/// Jitter: la mira oscila alrededor de un punto fijo. Se lleva la cuenta de lo ya movido,
/// así que todo lo que va también vuelve y no se acumula desvío.
/// </summary>
internal sealed class Jitter(Random rng)
{
    private readonly SmoothNoise _nx = new(rng, 0.05, 0.12), _ny = new(rng, 0.05, 0.12);
    private int _x, _y;

    public bool Displaced => _x != 0 || _y != 0;

    public (int dx, int dy) Step(double t, double ampX, double ampY) =>
        MoveTo((int)Math.Round(_nx.At(t) * ampX), (int)Math.Round(_ny.At(t) * ampY));

    /// <summary>Movimiento que devuelve la mira exactamente a donde estaba.</summary>
    public (int dx, int dy) Home() => MoveTo(0, 0);

    private (int, int) MoveTo(int x, int y)
    {
        var d = (x - _x, y - _y);
        (_x, _y) = (x, y);
        return d;
    }
}
