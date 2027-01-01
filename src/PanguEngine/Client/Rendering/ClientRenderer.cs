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
    private WorldRenderPasses? _worldPasses;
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
            WorldRenderPasses.DepthFormat,
            presenter.MaxFramesInFlight,
            RenderServices.TextureTable,
            RenderServices.Images,
            RenderServices.Glyphs);
        _itemRenderer = new ItemRenderer(device, blockModels, ClientRenderServices.ItemIcons,
            RenderServices.TextureTable);
        (_renderGraph, _windowOutput) = CreateRenderGraph();
    }

    private (RenderGraph Graph, RenderGraphTexture WindowOutput) CreateRenderGraph()
    {
        var graph = new RenderGraph(_device, _presenter.MaxFramesInFlight);
        var windowOutput = graph.ImportTexture(_presenter.ColorFormat);
        var color = new RenderGraphColorAttachment(windowOutput)
        {
            ClearColor = Color.FromLinear(0.008f, 0.01f, 0.016f, 1)
        };
        _worldPasses = _worldRenderer is null ? null : new WorldRenderPasses(graph, color);
        var uiDepth = _worldPasses?.ReadOnlyDepth ?? new RenderGraphDepthStencilAttachment(
            graph.CreateTexture(new RenderGraphTextureDescription
            {
                Format = WorldRenderPasses.DepthFormat,
                Usage = TextureUsage.DepthStencilAttachment
            }));
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "UI",
            ColorAttachments = [_worldPasses is null ? color : color with { LoadOperation = LoadOperation.Load }],
            DepthStencilAttachment = uiDepth
        }, DrawUI);
        graph.SetFinalUsage(windowOutput, RenderGraphOutputUsage.Present);
        graph.Compile();
        return (graph, windowOutput);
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
            _worldPasses!.SetFrame(null, default);
            return;
        }

        _worldRenderer = new WorldRenderer(
            _device,
            _presenter.ColorFormat,
            WorldRenderPasses.DepthFormat,
            _presenter.MaxFramesInFlight,
            RenderServices.TextureTable,
            world,
            _blockModels);
        ReplaceRenderGraph();
    }

    internal void DetachWorld()
    {
        _device.WaitIdle();
        _worldRenderer!.Destroy();
        RenderServices.TextureTable.SynchronizeIdle();
        _worldRenderer = null;
        ReplaceRenderGraph();
    }

    private void ReplaceRenderGraph()
    {
        var previous = _renderGraph;
        (_renderGraph, _windowOutput) = CreateRenderGraph();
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
                WorldRenderer? preparedRenderer = null;
                WorldRenderState state = default;
                if (game is not null)
                {
                    var selection = _uiManager.Hud.IsVisible ? game.SelectedBlock : null;
                    if (_worldRenderer!.TryPrepareDraw(frame, game, selection, out state, out uploadFailure))
                    {
                        preparedRenderer = _worldRenderer;
                        entry = game.EntryStatus;
                    }
                }

                _worldPasses?.SetFrame(preparedRenderer, state);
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

    private void DrawUI(RenderGraphContext context)
    {
        if (_uiCommands.Count > 0)
            _uiRenderer.Draw(context.Frame);
    }
}
