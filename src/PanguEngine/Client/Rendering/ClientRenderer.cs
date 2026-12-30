using PanguEngine.Client.Game;
using PanguEngine.Client.Rendering.Items;
using PanguEngine.Client.Rendering.World;
using PanguEngine.Client.Resources.Models;
using PanguEngine.Client.UI;
using PanguEngine.Client.World;
using PanguEngine.Graphics;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Rendering;
using PanguEngine.World.Chunking;

namespace PanguEngine.Client.Rendering;

internal sealed class ClientRenderer
{
    private const TextureFormat DepthStencilFormat = TextureFormat.Depth24UnormStencil8;

    private readonly GraphicsDevice _device;
    private readonly Presenter _presenter;
    private readonly UIManager _uiManager;
    private readonly BlockModelManager _blockModels;
    private readonly UiRenderer _uiRenderer;
    private readonly ItemRenderer _itemRenderer;
    private readonly DrawCommandList _uiCommands = new();
    private readonly ClientFrameTimeTracker _frameTimeTracker = new();
    private RenderGraph _renderGraph;
    private RenderGraphTexture _windowOutput;
    private WorldRenderer? _worldRenderer;
    private WorldRenderState _worldRenderState;
    private bool _drawWorld;
    private uint _preparedWidth;
    private uint _preparedHeight;
    private bool _destroyed;

    internal ClientRenderer(
        GraphicsDevice device,
        Presenter presenter,
        UIManager uiManager,
        BlockModelManager blockModels)
    {
        _device = device;
        _presenter = presenter;
        _uiManager = uiManager;
        _blockModels = blockModels;
        _uiRenderer = new UiRenderer(
            device,
            presenter.ColorFormat,
            DepthStencilFormat,
            presenter.MaxFramesInFlight,
            RenderServices.TextureTable,
            RenderServices.Images,
            RenderServices.Glyphs);
        _itemRenderer = new ItemRenderer(device, blockModels, ClientRenderServices.ItemIcons,
            RenderServices.TextureTable);
        (_renderGraph, _windowOutput) = CreateRenderGraph(null);
    }

    private (RenderGraph Graph, RenderGraphTexture WindowOutput) CreateRenderGraph(WorldRenderer? worldRenderer)
    {
        var graph = new RenderGraph(_device, _presenter.MaxFramesInFlight);
        var windowOutput = graph.ImportTexture(_presenter.ColorFormat);
        var depthStencil = graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = DepthStencilFormat,
            Usage = TextureUsage.DepthStencilAttachment
        });
        var shadowMaps = worldRenderer is null ? [] : AddShadowPasses(graph, worldRenderer);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "World",
            SampledTextures = shadowMaps,
            ColorAttachments =
            [
                new RenderGraphColorAttachment(windowOutput)
                {
                    ClearColor = Color.FromLinear(0.008f, 0.01f, 0.016f, 1)
                }
            ],
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depthStencil)
        }, DrawWorld, worldRenderer is null
            ? null
            : context => worldRenderer.Shadows.PrepareSampling(context, shadowMaps));
        if (worldRenderer is not null)
            AddTransparencyPasses(graph, windowOutput, depthStencil, shadowMaps, worldRenderer.Transparency);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "UI",
            ColorAttachments =
            [
                new RenderGraphColorAttachment(windowOutput) { LoadOperation = LoadOperation.Load }
            ],
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depthStencil)
            {
                DepthLoadOperation = LoadOperation.Load,
                StencilLoadOperation = LoadOperation.Load,
                ReadOnly = true
            }
        }, DrawUI);
        graph.SetFinalUsage(windowOutput, RenderGraphOutputUsage.Present);
        graph.Compile();
        return (graph, windowOutput);
    }

    private RenderGraphTexture[] AddShadowPasses(RenderGraph graph, WorldRenderer worldRenderer)
    {
        var maps = new RenderGraphTexture[ShadowCascade.Count];
        for (var index = 0; index < maps.Length; index++)
        {
            var cascade = index;
            var resolution = ShadowCascade.Resolution(cascade);
            maps[cascade] = graph.CreateTexture(new RenderGraphTextureDescription
            {
                Format = TextureFormat.Depth32Float,
                Usage = TextureUsage.DepthStencilAttachment | TextureUsage.Sampled,
                Size = new RenderGraphTextureSize(resolution, resolution)
            });
            graph.AddPass(new RenderGraphPassDescription
            {
                Name = $"ShadowCascade{cascade}",
                DepthStencilAttachment = new RenderGraphDepthStencilAttachment(maps[cascade])
            }, context =>
            {
                if (_drawWorld)
                    worldRenderer.DrawShadow(context, cascade);
            });
        }

        return maps;
    }

    private void AddTransparencyPasses(
        RenderGraph graph,
        RenderGraphTexture windowOutput,
        RenderGraphTexture depthStencil,
        RenderGraphTexture[] shadowMaps,
        OitRenderer transparency)
    {
        var accumulation = graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = OitRenderer.AccumulationFormat,
            Usage = TextureUsage.ColorAttachment | TextureUsage.Sampled
        });
        var revealage = graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = OitRenderer.RevealageFormat,
            Usage = TextureUsage.ColorAttachment | TextureUsage.Sampled
        });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "TranslucentAccumulate",
            SampledTextures = shadowMaps,
            ColorAttachments =
            [
                new RenderGraphColorAttachment(accumulation) { ClearColor = Color.FromLinear(0, 0, 0, 0) },
                new RenderGraphColorAttachment(revealage) { ClearColor = Color.FromLinear(1, 1, 1, 1) }
            ],
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depthStencil)
            {
                DepthLoadOperation = LoadOperation.Load,
                StencilLoadOperation = LoadOperation.Load,
                ReadOnly = true
            }
        }, DrawTranslucent);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "TranslucentResolve",
            SampledTextures = [accumulation, revealage],
            ColorAttachments =
            [
                new RenderGraphColorAttachment(windowOutput)
                {
                    LoadOperation = LoadOperation.Load,
                    StoreOperation = StoreOperation.Store
                }
            ]
        }, transparency.Resolve, context => transparency.PrepareResolve(context.Frame.FrameSlot,
            context.GetTexture(accumulation), context.GetTexture(revealage)));
    }

    /// <summary>
    /// Gets the rolling statistics of frames presented by this renderer.
    /// </summary>
    internal ClientFrameStatistics FrameStatistics => _frameTimeTracker.CreateSnapshot();

    internal bool TryGetBlockLight(BlockPos position, out ushort light)
    {
        if (_worldRenderer is null)
        {
            light = 0;
            return false;
        }

        return _worldRenderer.TryGetLight(position, out light);
    }

    internal void AttachWorld(ClientWorld world)
    {
        if (_worldRenderer is not null)
        {
            _device.WaitIdle();
            _worldRenderer.ChangeWorld(world);
            _drawWorld = false;
            return;
        }

        _worldRenderer = new WorldRenderer(
            _device,
            _presenter.ColorFormat,
            DepthStencilFormat,
            _presenter.MaxFramesInFlight,
            RenderServices.TextureTable,
            world,
            _blockModels);
        ReplaceRenderGraph(_worldRenderer);
    }

    internal void DetachWorld()
    {
        _device.WaitIdle();
        _worldRenderer!.Destroy();
        RenderServices.TextureTable.SynchronizeIdle();
        _worldRenderer = null;
        _drawWorld = false;
        ReplaceRenderGraph(null);
    }

    private void ReplaceRenderGraph(WorldRenderer? worldRenderer)
    {
        var previous = _renderGraph;
        (_renderGraph, _windowOutput) = CreateRenderGraph(worldRenderer);
        previous.Destroy();
    }

    internal void PrepareFrame(ClientGame? game, double worldAlpha)
    {
        _preparedWidth = _presenter.Width;
        _preparedHeight = _presenter.Height;
        if (game is not null)
            _worldRenderer!.PrepareFrame(game.Camera, worldAlpha);
    }

    internal void DrawFrame(ClientGame? game)
    {
        _uiCommands.Clear();
        if (!_presenter.TryBeginFrame(out var frame))
            return;

        var canDraw = frame.Width != 0 && frame.Height != 0
                                       && frame.Width == _preparedWidth && frame.Height == _preparedHeight;
        InvalidOperationException? uploadFailure = null;
        IStatusDisplay? entry = null;
        try
        {
            RenderServices.PrepareFrame(frame.FrameSlot);
            _itemRenderer.PrepareFrame(frame.FrameSlot);
            if (canDraw)
            {
                _drawWorld = false;
                if (game is not null)
                {
                    var selection = _uiManager.Hud.IsVisible ? game.SelectedBlock : null;
                    _drawWorld = _worldRenderer!.TryPrepareDraw(frame, game, selection, out _worldRenderState,
                        out uploadFailure);
                    if (_drawWorld)
                        entry = game.EntryStatus;
                }

                _uiManager.AppendDrawCommands(_uiCommands);
                _uiRenderer.PrepareDraw(frame, _uiCommands);
                if (_itemRenderer.PrepareDraw())
                    _uiRenderer.PrepareDraw(frame, _uiCommands);
                RenderServices.SynchronizeAfterBuild(frame.FrameSlot);
                _renderGraph.BindTexture(_windowOutput, frame.ColorOutput);
            }
        }
        catch
        {
            PresentWithoutDrawing(frame);
            throw;
        }

        if (!canDraw)
        {
            PresentWithoutDrawing(frame);
            return;
        }

        var commandList = frame.CommandList;
        commandList.BeginRecording();
        _itemRenderer.Draw(commandList);
        _uiRenderer.DrawShadows(frame);
        _renderGraph.Execute(frame);
        commandList.EndRecording();
        var presented = PresentFrame(frame);
        if (uploadFailure is not null)
            throw uploadFailure;
        if (entry is not null)
            game!.OnEntryFrameEnded(entry, presented);
    }

    private void PresentWithoutDrawing(Frame frame)
    {
        var commandList = frame.CommandList;
        commandList.BeginRecording();
        commandList.PrepareForPresent(frame.ColorOutput);
        commandList.EndRecording();
        PresentFrame(frame);
    }

    private bool PresentFrame(Frame frame)
    {
        if (!_presenter.TryEndFrame(frame))
            return false;
        _frameTimeTracker.RecordPresentedFrame();
        return true;
    }

    internal void Destroy()
    {
        if (_destroyed)
            return;
        _destroyed = true;

        _device.WaitIdle();
        _uiRenderer.Destroy();
        _itemRenderer.Destroy();
        _worldRenderer?.Destroy();
        _renderGraph.Destroy();
    }

    private void DrawWorld(RenderGraphContext context)
    {
        context.CommandList.SetViewport(0, 0, context.Width, context.Height);
        context.CommandList.SetScissor(0, 0, context.Width, context.Height);
        if (_drawWorld)
            _worldRenderer!.Draw(context.CommandList, context.Frame.FrameSlot, _worldRenderState);
    }

    private void DrawUI(RenderGraphContext context)
    {
        if (_uiCommands.Count > 0)
            _uiRenderer.Draw(context.Frame);
    }

    private void DrawTranslucent(RenderGraphContext context)
    {
        context.CommandList.SetViewport(0, 0, context.Width, context.Height);
        context.CommandList.SetScissor(0, 0, context.Width, context.Height);
        if (_drawWorld)
            _worldRenderer!.DrawTranslucent(context.CommandList, context.Frame.FrameSlot);
    }
}