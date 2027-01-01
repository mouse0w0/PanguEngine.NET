using PanguEngine.Client.Rendering.World;
using PanguEngine.Graphics;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Graphics;

public sealed class RenderGraphTests
{
    [Fact]
    public void ExecutesDeclaredPassesAndPreparesTheirInputsBeforeDrawing()
    {
        var device = new GraphicsTestDevice();
        var graph = new RenderGraph(device, 2);
        var color = graph.CreateTexture(ColorDescription());
        var window = graph.ImportTexture(TextureFormat.R8G8B8A8Srgb);
        var commands = new RenderGraphTestCommands();
        var output = CreateOutputView(device, 80, 60);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Producer",
            ColorAttachments = [new RenderGraphColorAttachment(color)]
        }, context =>
        {
            Assert.Equal(80u, context.Width);
            Assert.Same(commands.Renderings[^1].ColorAttachments[0].Attachment, context.GetTexture(color));
            commands.Events.Add("producer");
        });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Consumer",
            SampledTextures = [color],
            ColorAttachments = [new RenderGraphColorAttachment(window)]
        }, _ => commands.Events.Add("consumer"), prepare: context =>
        {
            Assert.Same(commands.SampledTextures[^1], context.GetTexture(color));
            commands.Events.Add("prepare");
        });
        graph.SetFinalUsage(window, RenderGraphOutputUsage.Present);
        graph.BindTexture(window, output);

        graph.Execute(new RenderGraphTestFrame(0, output, commands));

        Assert.Equal(["begin", "producer", "end", "sample", "prepare", "begin", "consumer", "end", "present"],
            commands.Events);
        var produced = commands.Renderings[0].ColorAttachments[0].Attachment;
        Assert.Same(produced, Assert.Single(commands.SampledTextures));
        Assert.Same(output, Assert.Single(commands.PresentedTextures));

        var reboundOutput = CreateOutputView(device, 80, 60);
        graph.BindTexture(window, reboundOutput);
        graph.Execute(new RenderGraphTestFrame(1, reboundOutput, commands, 1));

        Assert.Same(reboundOutput, commands.Renderings[^1].ColorAttachments[0].Attachment);
        Assert.Equal([output, reboundOutput], commands.PresentedTextures);
        graph.Destroy();
        Assert.False(output.IsDestroyed);
        Assert.False(reboundOutput.IsDestroyed);
        Assert.True(produced.IsDestroyed);
        Assert.True(produced.Texture.IsDestroyed);
    }

    [Fact]
    public void WorldPassesFilterVisibilityBeforeShadingAndReuseThePrepassDepth()
    {
        var device = new GraphicsTestDevice();
        var graph = new RenderGraph(device, 1);
        var output = CreateOutputView(device, 83, 57);
        var color = graph.ImportTexture(output.Format);
        graph.BindTexture(color, output);
        _ = new WorldRenderPasses(graph, new RenderGraphColorAttachment(color));
        var commands = new RenderGraphTestCommands();

        graph.Execute(new RenderGraphTestFrame(0, output, commands));

        const int prepass = ShadowCascade.Count;
        const int compute = prepass + 1;
        const int denoise = compute + 1;
        const int forward = denoise + 1;
        const int transparent = forward + 1;
        var depth = commands.Renderings[prepass].DepthStencilAttachment!.Value.Attachment;
        var normals = commands.Renderings[prepass].ColorAttachments[0].Attachment;
        var raw = commands.Renderings[compute].ColorAttachments[0].Attachment;
        var filtered = commands.Renderings[denoise].ColorAttachments[0].Attachment;
        Assert.True((depth.Texture.Usage & TextureUsage.Sampled) != 0);
        Assert.True(commands.PassInputs[compute].SetEquals([depth, normals]));
        Assert.True(commands.PassInputs[denoise].SetEquals([depth, normals, raw]));
        Assert.Contains(filtered, commands.PassInputs[forward]);
        Assert.DoesNotContain(raw, commands.PassInputs[forward]);
        Assert.DoesNotContain(raw, commands.PassInputs[transparent]);
        Assert.DoesNotContain(filtered, commands.PassInputs[transparent]);
        foreach (var pass in new[] { forward, transparent })
        {
            var attachment = commands.Renderings[pass].DepthStencilAttachment!.Value;
            Assert.Same(depth, attachment.Attachment);
            Assert.True(attachment.ReadOnly);
            Assert.Equal(LoadOperation.Load, attachment.DepthLoadOperation);
        }
        graph.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsReadsBeforeProductionOrAfterDiscard(bool discard)
    {
        var graph = new RenderGraph(new GraphicsTestDevice(), 1);
        var color = discard
            ? graph.ImportTexture(TextureFormat.R8G8B8A8Unorm)
            : graph.CreateTexture(ColorDescription());
        if (discard)
        {
            graph.AddPass(new RenderGraphPassDescription
            {
                Name = "Discard",
                ColorAttachments =
                [
                    new RenderGraphColorAttachment(color)
                    {
                        LoadOperation = LoadOperation.Load,
                        StoreOperation = StoreOperation.DontCare
                    }
                ]
            }, _ => { });
            graph.Compile();
            graph.SetFinalUsage(color, RenderGraphOutputUsage.Sampled);
        }
        else
        {
            var output = graph.ImportTexture(TextureFormat.R8G8B8A8Srgb);
            graph.AddPass(new RenderGraphPassDescription
            {
                Name = "Read",
                SampledTextures = [color],
                ColorAttachments = [new RenderGraphColorAttachment(output)]
            }, _ => { });
        }

        Assert.Throws<InvalidOperationException>(graph.Compile);
    }

    [Fact]
    public void RejectsFinalReadOfATextureWithoutAFormat()
    {
        var graph = new RenderGraph(new GraphicsTestDevice(), 1);
        var texture = graph.CreateTexture(ColorDescription() with { Format = TextureFormat.Undefined });
        graph.SetFinalUsage(texture, RenderGraphOutputUsage.Sampled);

        Assert.Throws<InvalidOperationException>(graph.Compile);
    }

    [Fact]
    public void RejectsSamplingAnAttachmentBeingWrittenByTheSamePass()
    {
        var graph = new RenderGraph(new GraphicsTestDevice(), 1);
        var texture = graph.ImportTexture(TextureFormat.R8G8B8A8Unorm);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Feedback",
            SampledTextures = [texture],
            ColorAttachments = [new RenderGraphColorAttachment(texture)]
        }, _ => { });

        Assert.Throws<InvalidOperationException>(graph.Compile);
    }

    [Fact]
    public void SavedWriteCanBeLoadedByFollowingPass()
    {
        var device = new GraphicsTestDevice();
        var graph = new RenderGraph(device, 1);
        var color = graph.CreateTexture(ColorDescription());
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Write",
            ColorAttachments = [new RenderGraphColorAttachment(color) { LoadOperation = LoadOperation.DontCare }]
        }, _ => { });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Overlay",
            ColorAttachments = [new RenderGraphColorAttachment(color) { LoadOperation = LoadOperation.Load }]
        }, _ => { });
        graph.SetFinalUsage(color, RenderGraphOutputUsage.Sampled);
        var output = CreateOutputView(device);
        var commands = new RenderGraphTestCommands();

        graph.Execute(new RenderGraphTestFrame(0, output, commands));

        Assert.Equal(2, commands.Renderings.Count);
        Assert.Equal(LoadOperation.Load, commands.Renderings[1].ColorAttachments[0].LoadOperation);
        Assert.Single(commands.SampledTextures);
    }

    [Fact]
    public void MixedAttachmentsResolveTypedDefaultsAndPreserveExplicitIntegerClears()
    {
        var device = new GraphicsTestDevice();
        var graph = new RenderGraph(device, 1);
        var color = graph.CreateTexture(ColorDescription());
        var signed = graph.CreateTexture(ColorDescription() with { Format = TextureFormat.R16Int });
        var ids = graph.CreateTexture(ColorDescription() with { Format = TextureFormat.R32UInt });
        var commands = new RenderGraphTestCommands();
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Mixed targets",
            ColorAttachments =
            [
                new RenderGraphColorAttachment(color),
                new RenderGraphColorAttachment(signed),
                new RenderGraphColorAttachment(ids)
            ]
        }, _ => { });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Clear IDs",
            ColorAttachments =
                [new RenderGraphColorAttachment(ids) { ClearColor = ColorClearValue.FromUInt(uint.MaxValue) }]
        }, _ => { });

        graph.Execute(new RenderGraphTestFrame(0, CreateOutputView(device), commands));

        var attachments = commands.Renderings[0].ColorAttachments;
        Assert.Equal(ColorClearValue.FromColor(Color.Black), attachments[0].ClearColor);
        Assert.Equal(ColorClearValue.FromInt(0), attachments[1].ClearColor);
        Assert.Equal(ColorClearValue.FromUInt(0), attachments[2].ClearColor);
        Assert.Equal(ColorClearValue.FromUInt(uint.MaxValue), commands.Renderings[1].ColorAttachments[0].ClearColor);
    }

    [Fact]
    public void RejectsDuplicateColorAttachmentsInsteadOfTreatingSlotsAsSequentialPasses()
    {
        var graph = new RenderGraph(new GraphicsTestDevice(), 1);
        var texture = graph.ImportTexture(TextureFormat.R8G8B8A8Unorm);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Duplicate outputs",
            ColorAttachments =
            [
                new RenderGraphColorAttachment(texture),
                new RenderGraphColorAttachment(texture) { LoadOperation = LoadOperation.Load }
            ]
        }, _ => { });

        Assert.Throws<InvalidOperationException>(graph.Compile);
    }

    [Theory]
    [InlineData(TextureFormat.Depth24UnormStencil8)]
    [InlineData(TextureFormat.Depth32FloatStencil8)]
    public void TracksDepthAndStencilContentSeparately(TextureFormat format)
    {
        var graph = new RenderGraph(new GraphicsTestDevice(), 1);
        var depth = graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = format,
            Usage = TextureUsage.DepthStencilAttachment
        });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "DepthOnlyContents",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
            {
                StencilStoreOperation = StoreOperation.DontCare
            }
        }, _ => { });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "LoadDepthOnly",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
            {
                DepthLoadOperation = LoadOperation.Load,
                StencilStoreOperation = StoreOperation.DontCare
            }
        }, _ => { });

        graph.Compile();

        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "LoadBoth",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
            {
                DepthLoadOperation = LoadOperation.Load,
                StencilLoadOperation = LoadOperation.Load
            }
        }, _ => { });

        Assert.Throws<InvalidOperationException>(graph.Compile);
    }

    [Fact]
    public void InitializedDepthCanBeUsedAsAReadOnlyAttachmentOnlyWhenLoaded()
    {
        var device = new GraphicsTestDevice();
        var graph = new RenderGraph(device, 1);
        var depth = graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = TextureFormat.Depth32Float,
            Usage = TextureUsage.DepthStencilAttachment | TextureUsage.Sampled
        });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Write depth",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
        }, _ => { });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Read depth",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
            {
                ReadOnly = true,
                DepthLoadOperation = LoadOperation.Load
            }
        }, _ => { });
        var commands = new RenderGraphTestCommands();
        var output = CreateOutputView(device);

        graph.Execute(new RenderGraphTestFrame(0, output, commands));

        Assert.Same(commands.Renderings[0].DepthStencilAttachment!.Value.Attachment,
            commands.Renderings[1].DepthStencilAttachment!.Value.Attachment);
        Assert.True(commands.Renderings[1].DepthStencilAttachment!.Value.ReadOnly);

        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Discard read-only input",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
            {
                ReadOnly = true,
                DepthLoadOperation = LoadOperation.DontCare
            }
        }, _ => { });

        Assert.Throws<InvalidOperationException>(graph.Compile);
    }

    [Fact]
    public void RejectsSamplingAnAttachmentEvenWhenDepthTestsAreReadOnly()
    {
        var graph = new RenderGraph(new GraphicsTestDevice(), 1);
        var depth = graph.ImportTexture(TextureFormat.Depth32Float);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Read-only attachment feedback",
            SampledTextures = [depth],
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
            {
                ReadOnly = true,
                DepthLoadOperation = LoadOperation.Load
            }
        }, _ => { });

        Assert.Throws<InvalidOperationException>(graph.Compile);
    }

    [Fact]
    public void ReusesFrameSlotsAndResizesOnlyTargetSizedResources()
    {
        var device = new GraphicsTestDevice();
        var graph = new RenderGraph(device, 2);
        var fixedDepth = graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = TextureFormat.Depth32Float,
            Usage = TextureUsage.DepthStencilAttachment | TextureUsage.Sampled,
            Size = new RenderGraphTextureSize(16, 16)
        });
        var color = graph.CreateTexture(ColorDescription());
        var depths = new List<TextureView>();
        var colors = new List<TextureView>();
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Depth",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(fixedDepth)
        }, context =>
        {
            Assert.Equal(16u, context.Width);
            Assert.Equal(16u, context.Height);
            depths.Add(context.GetTexture(fixedDepth));
        });
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Color",
            SampledTextures = [fixedDepth],
            ColorAttachments = [new RenderGraphColorAttachment(color)]
        }, context => colors.Add(context.GetTexture(color)));
        var small = CreateOutputView(device, 80, 60);
        var wide = CreateOutputView(device, 120, 60);
        var large = CreateOutputView(device, 120, 90);
        graph.Execute(new RenderGraphTestFrame(0, small, new RenderGraphTestCommands(), 10));
        graph.Execute(new RenderGraphTestFrame(1, small, new RenderGraphTestCommands(), 11));
        graph.Execute(new RenderGraphTestFrame(0, small, new RenderGraphTestCommands(), 12));
        graph.Execute(new RenderGraphTestFrame(0, wide, new RenderGraphTestCommands(), 13));

        Assert.NotSame(colors[0], colors[1]);
        Assert.Same(colors[0], colors[2]);
        Assert.NotSame(colors[0], colors[3]);
        Assert.True(colors[0].IsDestroyed);
        Assert.False(colors[1].IsDestroyed);
        Assert.Equal(120u, colors[3].Width);
        Assert.Same(depths[0], depths[3]);
        Assert.False(depths[0].IsDestroyed);

        graph.Execute(new RenderGraphTestFrame(0, large, new RenderGraphTestCommands(), 14));

        Assert.NotSame(colors[3], colors[4]);
        Assert.True(colors[3].IsDestroyed);
        Assert.False(colors[1].IsDestroyed);
        Assert.Equal(90u, colors[4].Height);
        Assert.Same(depths[0], depths[4]);
    }

    [Fact]
    public void CallbackFailureStopsFollowingPassesAndPropagatesFromExecute()
    {
        var device = new GraphicsTestDevice();
        var graph = new RenderGraph(device, 1);
        var output = graph.ImportTexture(TextureFormat.R8G8B8A8Srgb);
        var failure = new InvalidOperationException("draw failed");
        var called = false;
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Failure",
            ColorAttachments = [new RenderGraphColorAttachment(output)]
        }, _ => throw failure);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Later",
            ColorAttachments = [new RenderGraphColorAttachment(output) { LoadOperation = LoadOperation.Load }]
        }, _ => called = true);
        var view = CreateOutputView(device);
        graph.BindTexture(output, view);
        var commands = new RenderGraphTestCommands();

        var actual = Assert.Throws<InvalidOperationException>(() =>
            graph.Execute(new RenderGraphTestFrame(0, view, commands)));

        Assert.Same(failure, actual);
        Assert.False(called);
    }

    private static TextureView CreateOutputView(GraphicsTestDevice device, uint width = 1, uint height = 1)
    {
        var texture = device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8G8B8A8Srgb,
            Width = width,
            Height = height,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = TextureUsage.ColorAttachment
        });
        return device.CreateTextureView(texture, new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
    }

    private static RenderGraphTextureDescription ColorDescription() => new()
    {
        Format = TextureFormat.R8G8B8A8Unorm,
        Usage = TextureUsage.ColorAttachment | TextureUsage.Sampled
    };
}
