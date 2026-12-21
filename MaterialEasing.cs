using System.Windows;
using System.Windows.Media.Animation;

namespace WinTweaker.Helpers;

/// <summary>
/// Material 3 emphasized easing: cubic-bezier(0.2, 0.0, 0.0, 1.0).
/// WPF applies EaseInCore directly in EaseIn mode, so the curve is exposed
/// through EaseIn to keep the authored control points unchanged.
/// </summary>
public sealed class MaterialEasing : EasingFunctionBase
{
    public MaterialEasing()
    {
        EasingMode = EasingMode.EaseIn;
    }

    protected override Freezable CreateInstanceCore() => new MaterialEasing();

    protected override double EaseInCore(double normalizedTime)
    {
        const double x1 = 0.2, y1 = 0.0, x2 = 0.0, y2 = 1.0;
        double t = Math.Clamp(normalizedTime, 0.0, 1.0);

        // Newton iterations to invert the x(t) component of the cubic Bezier.
        for (int i = 0; i < 8; i++)
        {
            double x = Bezier(t, x1, x2);
            double dx = BezierDerivative(t, x1, x2);
            if (Math.Abs(x - normalizedTime) < 1e-6 || Math.Abs(dx) < 1e-6) break;
            t = Math.Clamp(t - (x - normalizedTime) / dx, 0.0, 1.0);
        }

        return Bezier(t, y1, y2);
    }

    private static double Bezier(double t, double p1, double p2)
    {
        double u = 1.0 - t;
        return 3.0 * u * u * t * p1 + 3.0 * u * t * t * p2 + t * t * t;
    }

    private static double BezierDerivative(double t, double p1, double p2)
    {
        double u = 1.0 - t;
        return 3.0 * u * u * p1 + 6.0 * u * t * (p2 - p1) + 3.0 * t * t * (1.0 - p2);
    }
}
