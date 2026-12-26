using PanguEngine.Maths;

namespace PanguEngine.Tests.Maths;

public sealed class FixedPointQuantizerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void ScaleMustBePositive(int scale) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new FixedPointQuantizer(scale));

    [Theory]
    [InlineData(100, 0.125, 12L, 0.12)]
    [InlineData(100, -0.375, -38L, -0.38)]
    [InlineData(1000, 3.14159, 3142L, 3.142)]
    [InlineData(16384, 0.4, 6554L, 6554d / 16384)]
    [InlineData(256, -0.08, -20L, -20d / 256)]
    public void RestoredValuesProvideTheSameBaseline(int scale, double value, long expected, double restored)
    {
        var quantizer = new FixedPointQuantizer(scale);
        Assert.True(quantizer.TryQuantize(value, out var units));
        Assert.Equal(expected, units);
        Assert.True(quantizer.TryDequantize(units, out var result));
        Assert.Equal(restored, result);
        Assert.True(quantizer.TryQuantize(result, out var again));
        Assert.Equal(units, again);
    }

    [Theory]
    [InlineData(16384, 0.4, 0.8, 6553, true, 13107d / 16384)]
    [InlineData(16384, 0.4, 0.5, 1638, false, 0.5)]
    [InlineData(100, 0.29, 0.291, 0, true, 0.29)]
    [InlineData(100, 0.291, 0.29, 0, false, 0.29)]
    [InlineData(1000, 1.2344, -1.2344, -2468, true, -1.234)]
    [InlineData(1, 0, int.MinValue, int.MinValue, false, int.MinValue)]
    [InlineData(1, 0, int.MaxValue, int.MaxValue, false, int.MaxValue)]
    public void DeltaUsesAbsoluteUnitsAndReportsOnlyTheEndpointsError(int scale, double start, double end,
        int expectedDelta, bool error, double expectedValue)
    {
        var quantizer = new FixedPointQuantizer(scale);
        Assert.True(quantizer.TryGetDelta(start, end, out var delta, out var hasError));
        Assert.Equal(expectedDelta, delta);
        Assert.Equal(error, hasError);
        Assert.True(quantizer.TryApplyDelta(start, 0, out var decodedStart));
        Assert.True(quantizer.TryApplyDelta(decodedStart, delta, out var decodedEnd));
        Assert.Equal(expectedValue, decodedEnd);
    }

    [Fact]
    public void DecimalScaleRejectsUnitsThatCannotSurviveConversionToDouble()
    {
        var quantizer = new FixedPointQuantizer(100);
        const long origin = 1L << 46;
        Assert.True(quantizer.TryQuantize(origin, out var units));
        Assert.Equal(origin * 100, units);
        Assert.False(quantizer.TryDequantize(units + 1, out _));
        Assert.False(quantizer.TryApplyDelta(origin, 1, out _));
        Assert.True(quantizer.TryApplyDelta(origin, 2, out var next));
        Assert.Equal(origin + 1d / 64, next);
    }

    [Fact]
    public void ValuesAndDeltasOutsideTheirRespectiveRangesAreRejected()
    {
        var quantizer = new FixedPointQuantizer(1);
        const long limit = (1L << 53) - 1;
        Assert.True(quantizer.TryApplyDelta(limit - 1, 1, out var last));
        Assert.Equal((double)limit, last);
        Assert.False(quantizer.TryApplyDelta(last, 1, out _));
        Assert.False(quantizer.TryApplyDelta(-last, -1, out _));
        Assert.False(quantizer.TryApplyDelta(limit + 1, -1, out _));
        Assert.False(quantizer.TryGetDelta(-limit, limit, out _, out _));
        Assert.False(quantizer.TryGetDelta(1, int.MinValue, out _, out _));
        Assert.False(quantizer.TryGetDelta(-1, int.MaxValue, out _, out _));
        Assert.False(quantizer.TryQuantize(double.NaN, out _));
        Assert.False(quantizer.TryGetDelta(double.NegativeInfinity, 0, out _, out _));
        Assert.False(quantizer.TryGetDelta(0, double.PositiveInfinity, out _, out _));
        Assert.False(new FixedPointQuantizer(1000).TryQuantize(double.MaxValue, out _));
    }
}
