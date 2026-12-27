using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DLN;

/// <summary>Una sola barra con dos puntas: mínimo y máximo. Con teclado: flechas para el máximo, Mayús + flechas para el mínimo.</summary>
public sealed class RangeSlider : FrameworkElement
{
    private const double Radius = 9, Thick = 8, DotGap = 9;
    private int _drag;

    public double Minimum { get; set; }
    public double Maximum { get; set; } = 1;
    public double Step { get; set; } = 0.5;
    public double Low { get; private set; }
    public double High { get; private set; } = 1;
    public Brush? Fill { get; set; }
    public Brush? Dots { get; set; }
    public event Action? Changed;

    public RangeSlider()
    {
        Height = 26;
        Cursor = Cursors.Hand;
        Focusable = true;
    }

    public void Set(double low, double high)
    {
        (Low, High) = (low, high);
        InvalidateVisual();
    }

    private double X(double v) => Radius + (v - Minimum) / (Maximum - Minimum) * (ActualWidth - 2 * Radius);

    private double At(double x)
    {
        double v = Minimum + (x - Radius) / Math.Max(1, ActualWidth - 2 * Radius) * (Maximum - Minimum);
        return Math.Clamp(Math.Round(v / Step) * Step, Minimum, Maximum);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double y = ActualHeight / 2, a = X(Low), b = X(High);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // para recibir el mouse en toda la barra
        for (double x = 3; x < ActualWidth - 2; x += DotGap)
            if (x < a - Radius || x > b + Radius) dc.DrawEllipse(Dots, null, new Point(x, y), 1.7, 1.7);
        dc.DrawRoundedRectangle(Fill, null, new Rect(a, y - Thick / 2, Math.Max(0, b - a), Thick), Thick / 2, Thick / 2);
        dc.DrawEllipse(Brushes.White, null, new Point(a, y), Radius, Radius);
        dc.DrawEllipse(Brushes.White, null, new Point(b, y), Radius, Radius);
        if (IsKeyboardFocused) dc.DrawEllipse(null, new Pen(Fill, 2), new Point(b, y), Radius + 3, Radius + 3);
    }

    private void Move(int thumb, double v)
    {
        double low = thumb == 1 ? Math.Min(v, High) : Low, high = thumb == 2 ? Math.Max(v, Low) : High;
        low = Math.Clamp(low, Minimum, Maximum);
        high = Math.Clamp(high, Minimum, Maximum);
        if (low == Low && high == High) return;
        Set(low, high);
        Changed?.Invoke();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        double x = e.GetPosition(this).X, a = Math.Abs(x - X(Low)), b = Math.Abs(x - X(High));
        _drag = a < b || (a == b && x < X(Low)) ? 1 : 2;
        Focus();
        CaptureMouse();
        Move(_drag, At(x));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag != 0) Move(_drag, At(e.GetPosition(this).X));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnLostMouseCapture(MouseEventArgs e) => _drag = 0;
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int dir = e.Key is Key.Left or Key.Down ? -1 : e.Key is Key.Right or Key.Up ? 1 : 0;
        if (dir == 0) return;
        bool low = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        Move(low ? 1 : 2, (low ? Low : High) + dir * Step);
        e.Handled = true;
    }
}
