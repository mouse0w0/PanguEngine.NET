using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PanguEngine.Client.Game;
using PanguEngine.Client.Resources.Models;
using PanguEngine.Client.World;
using PanguEngine.Graphics;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;
using GraphicsBuffer = PanguEngine.Graphics.Buffer;

namespace PanguEngine.Client.Rendering.World;

/// <summary>
/// Coordinates world rendering for a presentation target.
/// </summary>
internal sealed class WorldRenderer
{
    private static readonly Vector3D<float> AmbientColor = new(0.01f, 0.01f, 0.01f);

    private readonly DescriptorSetLayout _worldDescriptorLayout;
    private readonly GraphicsBuffer _worldBuffer;
    private readonly ulong _worldUniformStride;
    private readonly DescriptorSet[] _worldDescriptorSets;
    private readonly SkyRenderer _skyRenderer;
    private readonly ChunkRenderer _chunkRenderer;
    private readonly SelectionRenderer _selectionRenderer;
    private readonly PlayerRenderer _playerRenderer;
    private Daylight _daylight;
    private double _worldAlpha;

    /// <summary>
    /// Creates a world renderer.
    /// </summary>
    /// <param name="device">The graphics device.</param>
    /// <param name="colorFormat">The color attachment format.</param>
    /// <param name="depthStencilFormat">The depth/stencil attachment format.</param>
    /// <param name="frameSlotCount">The number of frame resource slots.</param>
    /// <param name="textureTable">The shared texture bindings.</param>
    /// <param name="world">The client world to render.</param>
    /// <param name="models">The loaded block models.</param>
    public WorldRenderer(
        GraphicsDevice device,
        TextureFormat colorFormat,
        TextureFormat depthStencilFormat,
        uint frameSlotCount,
        TextureTable textureTable,
        ClientWorld world,
        BlockModelManager models)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(world);

        _worldDescriptorLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(
                0,
                DescriptorType.UniformBuffer,
                ShaderStageFlags.Vertex | ShaderStageFlags.Fragment)
        ]));

        var worldUniformSize = (ulong)Unsafe.SizeOf<WorldUniform>();
        _worldUniformStride = device.GetAlignedUniformSize(worldUniformSize);
        _worldBuffer = device.CreateBuffer(new BufferDescription(
            checked(_worldUniformStride * frameSlotCount),
            BufferUsage.Uniform,
            MemoryUsage.CpuToGpu));

        var frameResourceCount = checked((int)frameSlotCount);
        _worldDescriptorSets = new DescriptorSet[frameResourceCount];
        for (var i = 0; i < _worldDescriptorSets.Length; i++)
        {
            _worldDescriptorSets[i] = device.CreateDescriptorSet(new DescriptorSetDescription(
                _worldDescriptorLayout,
                [
                    DescriptorSetBinding.UniformBuffer(
                        0,
                        _worldBuffer,
                        checked((ulong)i * _worldUniformStride),
                        worldUniformSize)
                ]));
        }

        Gtao = new GtaoRenderer(device, frameSlotCount);
        _skyRenderer = new SkyRenderer(device, colorFormat, depthStencilFormat);
        _chunkRenderer = new ChunkRenderer(
            device,
            colorFormat,
            depthStencilFormat,
            frameSlotCount,
            textureTable,
            _worldDescriptorLayout,
            Gtao,
            world,
            models);
        _selectionRenderer = new SelectionRenderer(
            device,
            colorFormat,
            depthStencilFormat,
            _worldDescriptorLayout,
            frameSlotCount);
        _playerRenderer = new PlayerRenderer(device, colorFormat, depthStencilFormat,
            _worldDescriptorLayout, frameSlotCount);
    }

    internal ShadowRenderer Shadows => _chunkRenderer.Shadows;

    internal GtaoRenderer Gtao { get; }

    internal OitRenderer Transparency => _chunkRenderer.Transparency;

    internal static Shader CreateShader(GraphicsDevice device, ShaderStage stage, string name, string? common = null)
    {
        var source = Engine.ResourceManager.ReadAllText($"pangu/shaders/{name}");
        if (common is not null)
            source = Engine.ResourceManager.ReadAllText($"pangu/shaders/{common}") + "\n" + source;
        var bytecode = ShaderCompiler.CompileGlsl(stage, source, name: name);
        return device.CreateShader(new ShaderDescription(stage, bytecode, name));
    }

    internal void ChangeWorld(ClientWorld world) => _chunkRenderer.ChangeWorld(world);

    internal bool TryGetLight(BlockPos position, out ushort light) =>
        _chunkRenderer.Chunks.TryGetLight(position, out light);

    private static void SetViewport(RenderGraphContext context)
    {
        context.CommandList.SetViewport(0, 0, context.Width, context.Height);
        context.CommandList.SetScissor(0, 0, context.Width, context.Height);
    }

    internal void DrawShadow(RenderGraphContext context, int cascade)
    {
        if (_daylight.LightDirection.Y <= 0)
            return;

        SetViewport(context);
        _chunkRenderer.DrawShadow(context.CommandList, context.Frame.FrameSlot, cascade);
    }

    internal void DrawDepthNormals(RenderGraphContext context, in Matrix4X4<float> view)
    {
        SetViewport(context);
        var frameSlot = context.Frame.FrameSlot;
        _chunkRenderer.DrawDepthNormals(context.CommandList, _worldDescriptorSets[frameSlot], frameSlot, view);
    }

    internal void DrawTranslucent(RenderGraphContext context)
    {
        SetViewport(context);
        var frameSlot = context.Frame.FrameSlot;
        _chunkRenderer.DrawTranslucent(context.CommandList, _worldDescriptorSets[frameSlot], frameSlot);
    }

    internal void PrepareFrame(Camera camera, double worldAlpha)
    {
        _worldAlpha = worldAlpha;
        _chunkRenderer.Chunks.Update(camera.Position);
    }

    internal bool TryPrepareDraw(
        Frame frame,
        ClientGame game,
        BlockHit? selection,
        out WorldRenderState worldRenderState,
        out InvalidOperationException? uploadFailure)
    {
        worldRenderState = default;
        var chunks = _chunkRenderer.Chunks;
        if (!chunks.AreUploadsReady(game.IsEnteringWorld, out uploadFailure))
            return false;
        if (game.IsEnteringWorld && (!game.HasEntryData || game.EntryChunk is { } target && !chunks.IsReady(target)))
            return false;

        var world = chunks.World;
        var camera = game.Camera;
        camera.AspectRatio = (double)frame.Width / frame.Height;
        worldRenderState = camera.CreateWorldRenderState();
        _daylight = Daylight.Calculate(world.TimeOfDay);
        var worldUniform = new WorldUniform(
            worldRenderState.ViewProjection,
            (Vector3D<float>)_daylight.LightDirection,
            _daylight.DirectLight,
            AmbientColor,
            _daylight.SkyLight);
        _worldBuffer.Write(
            worldUniform,
            checked(frame.FrameSlot * _worldUniformStride));
        _chunkRenderer.PrepareDraw(frame.FrameSlot, camera, worldRenderState, _daylight.LightDirection);
        _selectionRenderer.Prepare(frame.FrameSlot, world, selection);
        _playerRenderer.Prepare(frame.FrameSlot, world, worldRenderState, _worldAlpha);
        return true;
    }

    internal void Draw(RenderGraphContext context, in WorldRenderState worldRenderState, TextureView visibility)
    {
        SetViewport(context);
        var commandList = context.CommandList;
        var frameSlot = context.Frame.FrameSlot;
        var descriptorSet = _worldDescriptorSets[frameSlot];
        _skyRenderer.Draw(context, worldRenderState, _daylight);
        _chunkRenderer.Draw(commandList, descriptorSet, frameSlot, Gtao.GetVisibilitySet(frameSlot, visibility));
        _selectionRenderer.Draw(commandList, descriptorSet, frameSlot, worldRenderState);
        _playerRenderer.Draw(commandList, descriptorSet, frameSlot);
    }

    /// <summary>
    /// Releases resources owned by this renderer.
    /// </summary>
    public void Destroy()
    {
        _playerRenderer.Destroy();
        _selectionRenderer.Destroy();
        _chunkRenderer.Destroy();
        _skyRenderer.Destroy();
        Gtao.Destroy();
        foreach (var descriptorSet in _worldDescriptorSets)
            descriptorSet.Destroy();
        _worldDescriptorLayout.Destroy();
        _worldBuffer.Destroy();
    }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct WorldUniform(
    Matrix4X4<float> viewProjection,
    Vector3D<float> lightDirection,
    Vector3D<float> lightColor,
    Vector3D<float> ambientColor,
    Vector3D<float> skyColor)
{
    internal readonly Matrix4X4<float> ViewProjection = viewProjection;

    internal readonly Vector4D<float> LightDirection = new(
        lightDirection.X,
        lightDirection.Y,
        lightDirection.Z,
        0);

    internal readonly Vector4D<float> LightColor = new(lightColor.X, lightColor.Y, lightColor.Z, 0);
    internal readonly Vector4D<float> AmbientColor = new(ambientColor.X, ambientColor.Y, ambientColor.Z, 0);
    internal readonly Vector4D<float> SkyColor = new(skyColor.X, skyColor.Y, skyColor.Z, 0);
}