using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PanguEngine.Client.Game;
using PanguEngine.Graphics;
using Silk.NET.Maths;

namespace PanguEngine.Client.Rendering.World;

internal sealed class SkyRenderer
{
    private readonly GraphicsPipeline _pipeline;

    internal SkyRenderer(GraphicsDevice device, TextureFormat colorFormat, TextureFormat depthStencilFormat)
    {
        var vertex = WorldRenderer.CreateShader(device, ShaderStage.Vertex, "fullscreen.vert");
        try
        {
            var fragment = WorldRenderer.CreateShader(device, ShaderStage.Fragment, "sky.frag");
            try
            {
                _pipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
                {
                    Shaders = [vertex, fragment],
                    VertexInput = VertexInputDescription.Empty,
                    ColorAttachmentFormats = [colorFormat],
                    DescriptorSetLayouts = [],
                    PushConstantRanges =
                    [
                        new PushConstantRangeDescription(ShaderStageFlags.Fragment, 0, (uint)Unsafe.SizeOf<SkyParameters>())
                    ],
                    Rasterizer = new RasterizerDescription { CullMode = CullMode.None },
                    DepthStencilAttachmentFormat = depthStencilFormat
                });
            }
            finally
            {
                fragment.Destroy();
            }
        }
        finally
        {
            vertex.Destroy();
        }
    }

    internal void Draw(RenderGraphContext context, in WorldRenderState state, in Daylight daylight)
    {
        var parameters = new SkyParameters(state, daylight, context.Width, context.Height);
        var commands = context.CommandList;
        commands.SetGraphicsPipeline(_pipeline);
        commands.SetPushConstants(ShaderStageFlags.Fragment, 0, parameters);
        commands.Draw(3);
    }

    internal void Destroy() => _pipeline.Destroy();
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct SkyParameters
{
    internal readonly Vector4D<float> Projection;
    internal readonly Vector4D<float> WorldUp;
    internal readonly Vector4D<float> Zenith;
    internal readonly Vector4D<float> Horizon;
    internal readonly Vector4D<float> SunDirection;
    internal readonly Vector4D<float> SunRight;
    internal readonly Vector4D<float> SunUp;
    internal readonly Vector4D<float> SunColorAndHalfSize;

    internal SkyParameters(in WorldRenderState state, in Daylight daylight, uint width, uint height)
    {
        var projection = state.GetScreenProjection(width, height);
        Projection = new(projection.X, projection.Y, width, height);
        WorldUp = new(state.View.M21, state.View.M22, state.View.M23, 0);
        Zenith = new(daylight.Zenith, 0);
        Horizon = new(daylight.Horizon, 0);
        SunDirection = new Vector4D<float>((Vector3D<float>)daylight.SunDirection, 0) * state.View;
        SunRight = new Vector4D<float>((Vector3D<float>)daylight.SunRight, 0) * state.View;
        SunUp = new Vector4D<float>((Vector3D<float>)daylight.SunUp, 0) * state.View;
        SunColorAndHalfSize = new(daylight.SunColor, (float)Daylight.SunHalfSize);
    }
}
