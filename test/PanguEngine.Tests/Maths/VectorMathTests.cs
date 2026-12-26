using PanguEngine.Maths;

namespace PanguEngine.Tests.Maths;

public sealed class VectorMathTests
{
    [Theory]
    [InlineData(1e-200)]
    [InlineData(1e200)]
    public void ExtremeDistancesPreserveTheThreeDimensionalComparison(double limit)
    {
        Assert.False(VectorMath.ExceedsDistance(default, new(limit, 0, 0), limit));
        Assert.False(VectorMath.ExceedsDistance(default, new(limit / 2, limit / 2, 0), limit));
        Assert.True(VectorMath.ExceedsDistance(default, new(limit * 0.8, limit * 0.8, 0), limit));
    }
}
