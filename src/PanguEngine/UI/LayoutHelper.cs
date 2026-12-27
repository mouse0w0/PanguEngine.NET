namespace PanguEngine.UI;

internal static class LayoutHelper
{
    private const int RoundUpNormalizationDigits = 8;
    private const double PhysicalSnapTolerance = 1e-10;

    internal static double SubtractLength(double available, double reserved) =>
        double.IsPositiveInfinity(available) ? available : Math.Max(0, available - reserved);

    internal static Size SubtractSize(Size size, double reservedWidth, double reservedHeight) => new(
        SubtractLength(size.Width, reservedWidth),
        SubtractLength(size.Height, reservedHeight));

    internal static Size SubtractThickness(Size size, Thickness thickness) =>
        SubtractSize(size, thickness.Left + thickness.Right, thickness.Top + thickness.Bottom);

    internal static double AddFinite(double value, double addition, string message)
    {
        var result = value + addition;
        if (!double.IsFinite(result))
            throw new InvalidOperationException(message);
        return result;
    }

    internal static Size AddThickness(Size size, Thickness thickness)
    {
        const string message = "Measurement produced a non-finite desired size.";
        return new Size(
            AddFinite(size.Width + thickness.Left, thickness.Right, message),
            AddFinite(size.Height + thickness.Top, thickness.Bottom, message));
    }

    internal static double RoundLayoutValue(double value, double scale) =>
        RoundCore(value, scale, roundUp: false);

    internal static double RoundLayoutValueUp(double value, double scale) =>
        RoundCore(value, scale, roundUp: true);

    internal static Point RoundLayoutPoint(Point value, double scale) =>
        new(
            RoundLayoutValue(value.X, scale),
            RoundLayoutValue(value.Y, scale));

    internal static Size RoundLayoutSizeUp(Size value, double scale) =>
        new(
            RoundLayoutValueUp(value.Width, scale),
            RoundLayoutValueUp(value.Height, scale));

    internal static Thickness RoundLayoutThickness(Thickness value, double scale) =>
        new(
            RoundLayoutValue(value.Left, scale),
            RoundLayoutValue(value.Top, scale),
            RoundLayoutValue(value.Right, scale),
            RoundLayoutValue(value.Bottom, scale));

    internal static Rect RoundLayoutRect(Rect value, double scale) =>
        new(
            RoundLayoutValue(value.X, scale),
            RoundLayoutValue(value.Y, scale),
            RoundLayoutValueUp(value.Width, scale),
            RoundLayoutValueUp(value.Height, scale));

    private static double RoundCore(double value, double scale, bool roundUp)
    {
        var adjustedValue = value;
        if (roundUp)
        {
            adjustedValue = Math.Round(value, RoundUpNormalizationDigits, MidpointRounding.ToZero);
            if (value > 0 && adjustedValue == 0)
                adjustedValue = value;
        }

        var physicalValue = adjustedValue * scale;
        if (!double.IsFinite(physicalValue))
            throw new InvalidOperationException("Layout rounding produced a non-finite physical value.");

        if (roundUp)
        {
            var nearest = Math.Round(physicalValue, MidpointRounding.AwayFromZero);
            if (nearest > 0 && physicalValue > nearest &&
                physicalValue - nearest <= PhysicalSnapTolerance &&
                physicalValue == Math.BitIncrement(nearest))
                physicalValue = nearest;
        }

        var roundedPhysicalValue = roundUp
            ? Math.Ceiling(physicalValue)
            : Math.Round(physicalValue);
        var result = roundedPhysicalValue / scale;
        if (!double.IsFinite(result))
            throw new InvalidOperationException("Layout rounding produced a non-finite logical value.");

        return result;
    }
}