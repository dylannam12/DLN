using System.Diagnostics;

namespace DLN.Core;

/// <summary>
/// Dice si el cursor se ve en pantalla. Minecraft 1.7.10/1.8.9 no siempre "oculta" el cursor:
/// a veces pone uno transparente. Por eso se dibuja el cursor actual en una imagen propia
/// y se mira si pintó algo. Se usa desde un solo hilo.
/// </summary>
internal sealed unsafe class CursorProbe : IDisposable
{
    private const int Size = 64;
    private readonly nint _dc, _bmp, _old;
    private readonly uint* _bits;
    private nint _lastCursor = -1;
    private long _lastCheck;
    private bool _lastVisible = true;

    public CursorProbe()
    {
        _dc = Native.CreateCompatibleDC(0);
        var h = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Native.BITMAPINFOHEADER), biWidth = Size, biHeight = -Size, biPlanes = 1, biBitCount = 32
        };
        _bmp = Native.CreateDIBSection(_dc, &h, 0, out nint bits, 0, 0);
        _bits = (uint*)bits;
        _old = Native.SelectObject(_dc, _bmp);
    }

    public bool IsVisible()
    {
        var ci = new Native.CURSORINFO { cbSize = sizeof(Native.CURSORINFO) };
        if (!Native.GetCursorInfo(&ci)) return true; // ante la duda, no hacer clic
        if ((ci.flags & Native.CURSOR_SHOWING) == 0 || ci.hCursor == 0) return false;

        long now = Stopwatch.GetTimestamp();
        if (ci.hCursor == _lastCursor && now - _lastCheck < Stopwatch.Frequency / 2) return _lastVisible;
        _lastCursor = ci.hCursor;
        _lastCheck = now;
        return _lastVisible = Paints(ci.hCursor, 0x00FFFFFF) || Paints(ci.hCursor, 0x00000000);
    }

    private bool Paints(nint cursor, uint background)
    {
        if (_bits == null) return true;
        var span = new Span<uint>(_bits, Size * Size);
        span.Fill(background);
        if (!Native.DrawIconEx(_dc, 0, 0, cursor, 0, 0, 0, 0, 3)) return true;
        Native.GdiFlush();
        foreach (uint p in span)
            if ((p & 0x00FFFFFF) != background) return true;
        return false;
    }

    public void Dispose()
    {
        Native.SelectObject(_dc, _old);
        Native.DeleteObject(_bmp);
        Native.DeleteDC(_dc);
    }
}
