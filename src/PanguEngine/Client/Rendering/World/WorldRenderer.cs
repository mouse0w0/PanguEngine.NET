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
    private static readonly Vector3D<double> LightDirection =
        Vector3D.Normalize(new Vector3D<double>(1, 2, 1));

    private static readonly Vector3D<float> LightColor = new(0.8f, 0.8f, 0.8f);
    private static readonly Vector3D<float> AmbientColor = new(0.01f, 0.01f, 0.01f);

    private readonly DescriptorSetLayout _worldDescriptorLayout;
    private readonly GraphicsBuffer _worldBuffer;
    private readonly ulong _worldUniformStride;
    private readonly DescriptorSet[] _worldDescriptorSets;
    private readonly ChunkRenderer _chunkRenderer;
    private readonly SelectionRenderer _selectionRenderer;
    private readonly PlayerRenderer _playerRenderer;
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

        _chunkRenderer = new ChunkRenderer(
            device,
            colorFormat,
            depthStencilFormat,
            frameSlotCount,
            textureTable,
            _worldDescriptorLayout,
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

    internal OitRenderer Transparency => _chunkRenderer.Transparency;

    internal static Shader CreateLitFragmentShader(GraphicsDevice device, string name)
    {
        var lighting = Engine.ResourceManager.ReadAllText("pangu/shaders/world_lighting.glsl");
        var material = Engine.ResourceManager.ReadAllText($"pangu/shaders/{name}");
        var bytecode = ShaderCompiler.CompileGlsl(ShaderStage.Fragment, lighting + "\n" + material, name: name);
        return device.CreateShader(new ShaderDescription(ShaderStage.Fragment, bytecode, name));
    }

    internal void ChangeWorld(ClientWorld world) => _chunkRenderer.ChangeWorld(world);

    internal bool TryGetLight(BlockPos position, out ushort light) =>
        _chunkRenderer.Chunks.TryGetLight(position, out light);

    internal void DrawShadow(RenderGraphContext context, int cascade)
    {
        context.CommandList.SetViewport(0, 0, context.Width, context.Height);
        context.CommandList.SetScissor(0, 0, context.Width, context.Height);
        _chunkRenderer.DrawShadow(context.CommandList, context.Frame.FrameSlot, cascade);
    }

    internal void DrawTranslucent(CommandList commandList, uint frameSlot)
    {
        var descriptorSet = _worldDescriptorSets[checked((int)frameSlot)];
        _chunkRenderer.DrawTranslucent(commandList, descriptorSet, frameSlot);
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
        var worldUniform = new WorldUniform(
            worldRenderState.ViewProjection,
            (Vector3D<float>)LightDirection,
            LightColor,
            AmbientColor,
            world.SkyLightColor,
            world.SkyLightIntensity);
        _worldBuffer.Write(
            worldUniform,
            checked(frame.FrameSlot * _worldUniformStride));
        _chunkRenderer.PrepareDraw(frame.FrameSlot, camera, worldRenderState, LightDirection);
        _selectionRenderer.Prepare(frame.FrameSlot, world, selection);
        _playerRenderer.Prepare(frame.FrameSlot, world, worldRenderState, _worldAlpha);
        return true;
    }

    internal void Draw(
        CommandList commandList,
        uint frameSlot,
        WorldRenderState worldRenderState)
    {
        var descriptorSet = _worldDescriptorSets[checked((int)frameSlot)];
        _chunkRenderer.Draw(commandList, descriptorSet, frameSlot);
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
    Vector3D<float> skyColor,
    float skyIntensity)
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
    internal readonly Vector4D<float> SkySettings = new(skyIntensity, 0, 0, 0);
}