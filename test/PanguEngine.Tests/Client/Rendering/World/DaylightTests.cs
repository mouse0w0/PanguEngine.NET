using PanguEngine.Client.Game;
using PanguEngine.Client.Rendering.World;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.Rendering.World;

public sealed class DaylightTests
{
    [Fact]
    public void DirectLightStaysAboveTheHorizonAtSunriseAndSunset()
    {
        var sunrise = Daylight.Calculate(new TimeOnly(6, 0));
        var morning = Daylight.Calculate(new TimeOnly(6, 30));
        var noon = Daylight.Calculate(new TimeOnly(12, 0));
        var sunset = Daylight.Calculate(new TimeOnly(18, 0));

        Assert.Equal(Vector3D<double>.UnitX, sunrise.SunDirection);
        Assert.Equal(-Vector3D<double>.UnitX, sunset.SunDirection);
        Assert.InRange(noon.SunDirection.Y, 0.866, 0.867);
        Assert.True(noon.SunDirection.Z > 0);
        Assert.Equal(noon.SunDirection, noon.LightDirection);
        Assert.InRange(sunrise.LightDirection.Y, 0.034, 0.036);
        Assert.InRange(sunset.LightDirection.Y, 0.034, 0.036);
        Assert.True(sunrise.LightDirection.X > 0 && sunset.LightDirection.X < 0);
        Assert.True(sunrise.DirectLight.X > 0 && sunrise.DirectLight.X < noon.DirectLight.X);
        Assert.True(morning.DirectLight.X > morning.DirectLight.Z);
    }

    [Theory]
    [InlineData(6, -10)]
    [InlineData(18, 10)]
    public void GroundShadowsFadeGraduallyAtDawnAndDusk(int hour, int minuteOffset)
    {
        var time = new TimeOnly(hour, 0);
        var horizon = Daylight.Calculate(time);
        var low = Daylight.Calculate(time.AddMinutes(minuteOffset));
        var dark = Daylight.Calculate(time.AddMinutes(2 * minuteOffset));

        Assert.True(low.SunDirection.Y < 0 && low.LightDirection.Y > 0);
        Assert.True(low.LightDirection.Y < horizon.LightDirection.Y);
        Assert.True(low.DirectLight.X < horizon.DirectLight.X);
        var groundAtHorizon = horizon.DirectLight.X * horizon.LightDirection.Y;
        var groundAtLowSun = low.DirectLight.X * low.LightDirection.Y;
        Assert.InRange(groundAtLowSun / groundAtHorizon, 0.24, 0.26);
        Assert.Equal(0.75f, horizon.DirectLight.X);
        Assert.True(dark.LightDirection.Y <= 0);
        Assert.Equal(Vector3D<float>.Zero, dark.DirectLight);
    }

    [Fact]
    public void SkyProjectsTheFullSunCenterAndAxesIntoViewSpace()
    {
        var camera = new Camera(new(42, 18, -31), 180, 0);
        var sunset = Daylight.Calculate(new TimeOnly(18, 0));
        var sky = new SkyParameters(camera.CreateWorldRenderState(), sunset, 1080, 1080);
        Assert.Equal(0f, sky.SunDirection.Y);
        Assert.Equal(-1f, sky.SunDirection.Z);

        camera.Yaw = 0;
        sky = new SkyParameters(camera.CreateWorldRenderState(), sunset, 1080, 1080);
        Assert.Equal(1f, sky.SunDirection.Z);

        camera.Yaw = 90;
        camera.Pitch = 60;
        var noon = Daylight.Calculate(new TimeOnly(12, 0));
        sky = new SkyParameters(camera.CreateWorldRenderState(), noon, 1080, 1080);
        Assert.InRange(MathF.Abs(sky.SunDirection.Z + 1), 0f, 0.00001f);
        Assert.InRange(MathF.Abs(sky.SunUp.Y - 1), 0f, 0.00001f);
        Assert.InRange(MathF.Abs(sky.SunRight.X - 1), 0f, 0.00001f);
    }

    [Fact]
    public void TwilightContinuesPastSunsetAndTheSkyIsContinuousAtMidnight()
    {
        var before = Daylight.Calculate(new TimeOnly(17, 59, 59));
        var after = Daylight.Calculate(new TimeOnly(18, 0, 1));
        var evening = Daylight.Calculate(new TimeOnly(18, 30));
        var midnight = Daylight.Calculate(TimeOnly.MinValue);
        var previous = Daylight.Calculate(TimeOnly.MaxValue);

        Assert.InRange(Math.Abs(before.Horizon.X - after.Horizon.X), 0f, 0.001f);
        Assert.InRange(Math.Abs(before.DirectLight.X - after.DirectLight.X), 0f, 0.002f);
        Assert.True(after.SkyLight.X > evening.SkyLight.X);
        Assert.True(evening.SkyLight.X > midnight.SkyLight.X && midnight.SkyLight.X > 0);
        Assert.Equal(Vector3D<float>.Zero, midnight.DirectLight);
        Assert.Equal(previous.Horizon, midnight.Horizon);
        Assert.Equal(previous.Zenith, midnight.Zenith);
    }
}