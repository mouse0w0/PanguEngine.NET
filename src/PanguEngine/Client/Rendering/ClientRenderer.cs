using PanguEngine.Client.Game;
using PanguEngine.Client.Rendering.Items;
using PanguEngine.Client.Rendering.World;
using PanguEngine.Client.Resources.Models;
using PanguEngine.Client.UI;
using PanguEngine.Client.World;
using PanguEngine.Graphics;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Rendering;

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
    private readonly RenderGraph _renderGraph;
    private readonly RenderGraphTexture _windowOutput;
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
        _renderGraph = new RenderGraph(device, presenter.MaxFramesInFlight);
        _windowOutput = _renderGraph.ImportTexture(presenter.ColorFormat);
        var depthStencil = _renderGraph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = DepthStencilFormat,
            Usage = TextureUsage.DepthStencilAttachment
        });
        _renderGraph.AddPass(new RenderGraphPassDescription
        {
            Name = "World",
            ColorAttachments =
            [
                new RenderGraphColorAttachment(_windowOutput)
                {
                    ClearColor = Color.FromLinear(0.008f, 0.01f, 0.016f, 1)
                }
            ],
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depthStencil)
        }, DrawWorld);
        _renderGraph.AddPass(new RenderGraphPassDescription
        {
            Name = "UI",
            ColorAttachments =
            [
                new RenderGraphColorAttachment(_windowOutput) { LoadOperation = LoadOperation.Load }
            ],
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depthStencil)
            {
                DepthLoadOperation = LoadOperation.Load,
                StencilLoadOperation = LoadOperation.Load,
                ReadOnly = true
            }
        }, DrawUI);
        _renderGraph.SetFinalUsage(_windowOutput, RenderGraphOutputUsage.Present);
        _renderGraph.Compile();
    }

    /// <summary>
    /// Gets the rolling statistics of frames presented by this renderer.
    /// </summary>
    internal ClientFrameStatistics FrameStatistics => _frameTimeTracker.CreateSnapshot();

    internal void AttachWorld(ClientWorld world)
    {
        _worldRenderer = new WorldRenderer(
            _device,
            _presenter.ColorFormat,
            DepthStencilFormat,
            _presenter.MaxFramesInFlight,
            RenderServices.TextureTable,
            world,
            _blockModels);
    }

    internal void DetachWorld()
    {
        _device.WaitIdle();
        _worldRenderer!.Destroy();
        RenderServices.TextureTable.SynchronizeIdle();
        _worldRenderer = null;
        _drawWorld = false;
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
        _uiManager.AppendDrawCommands(_uiCommands);
        if (!_presenter.TryBeginFrame(out var frame))
            return;

        var commandList = frame.CommandList;
        var canDraw = frame.Width != 0 && frame.Height != 0
                                       && frame.Width == _preparedWidth
                                       && frame.Height == _preparedHeight;
        InvalidOperationException? uploadFailure = null;
        try
        {
            try
            {
                RenderServices.PrepareFrame(frame.FrameSlot);
                _itemRenderer.PrepareFrame(frame.FrameSlot);
                if (canDraw)
                {
                    _drawWorld = false;
                    if (game is not null)
                    {
                        uploadFailure = _worldRenderer!.PrepareDraw(
                            frame, game.Camera, game.SelectedBlock, out _worldRenderState);
                        _drawWorld = uploadFailure is null;
                    }

                    _uiRenderer.PrepareDraw(frame, _uiCommands);
                    if (_itemRenderer.PrepareDraw())
                        _uiRenderer.PrepareDraw(frame, _uiCommands);
                    RenderServices.SynchronizeAfterBuild(frame.FrameSlot);
                    _renderGraph.BindTexture(_windowOutput, frame.ColorOutput);
                }
            }
            catch
            {
                commandList.BeginRecording();
                commandList.PrepareForPresent(frame.ColorOutput);
                commandList.EndRecording();
                throw;
            }

            commandList.BeginRecording();
            if (canDraw)
            {
                _itemRenderer.Draw(commandList);
                _renderGraph.Execute(frame);
            }
            else
            {
                commandList.PrepareForPresent(frame.ColorOutput);
            }

            commandList.EndRecording();
        }
        finally
        {
            _presenter.EndFrame(frame);
            _frameTimeTracker.RecordPresentedFrame();
        }

        if (uploadFailure is not null)
            throw uploadFailure;
    }

    internal void Destroy()
    {
        if (_destroyed)
            return;
        _destroyed = true;

        _device.WaitIdle();
        _uiRenderer.Destroy();
        _renderGraph.Destroy();
        _itemRenderer.Destroy();
        _worldRenderer?.Destroy();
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
}