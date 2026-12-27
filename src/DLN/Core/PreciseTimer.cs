using System.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace DLN.Core;

/// <summary>Temporizador de alta resolución de Windows: preciso y sin gastar CPU esperando.</summary>
internal sealed unsafe class PreciseTimer : IDisposable
{
    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle(nint h) => SafeWaitHandle = new SafeWaitHandle(h, true);
    }

    private readonly TimerHandle _timer;
    private readonly WaitHandle[] _handles;
    private readonly bool _legacy;

    public PreciseTimer(WaitHandle signal)
    {
        const uint highResolution = 2, allAccess = 0x1F0003;
        nint h = Native.CreateWaitableTimerExW(0, null, highResolution, allAccess);
        if (h == 0) // Windows viejo: usar el temporizador común con resolución de 1 ms
        {
            _legacy = true;
            Native.timeBeginPeriod(1);
            h = Native.CreateWaitableTimerExW(0, null, 0, allAccess);
        }
        _timer = new TimerHandle(h);
        _handles = [signal, _timer];
    }

    /// <summary>Espera hasta ese instante, o vuelve antes si cambió algo (por ejemplo, soltaste el botón).</summary>
    public void WaitUntil(long timestamp)
    {
        long ticks = (long)((timestamp - Stopwatch.GetTimestamp()) * (10_000_000.0 / Stopwatch.Frequency));
        if (ticks <= 0) return;
        long due = -ticks;
        Native.SetWaitableTimer(_timer.SafeWaitHandle.DangerousGetHandle(), &due, 0, 0, 0, false);
        WaitHandle.WaitAny(_handles);
    }

    public void Dispose()
    {
        _timer.Dispose();
        if (_legacy) Native.timeEndPeriod(1);
    }
}
