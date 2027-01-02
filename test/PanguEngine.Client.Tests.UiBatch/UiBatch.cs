using PanguEngine.Client.UI;
using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Rendering;
using PanguEngine.Windowing;
using VectorPath = PanguEngine.UI.Controls.Path;

namespace PanguEngine.Client.Tests.UiBatch;

internal static class UiBatch
{
    private static void Main() =>
        ClientTestApp.Run(new UiBatchScene());
}

internal sealed class UiBatchScene : IClientTestScene
{
    private const double UiScale = 1.25;
    private Presenter _presenter = null!;
    private UiRenderer _renderer = null!;
    private UIManager _uiManager = null!;
    private UiBatchNode _root = null!;
    private GameMenu _menu = null!;
    private Image _firstImage = null!;
    private Image _secondImage = null!;
    private Image _thirdImage = null!;
    private Image _fourthImage = null!;
    private Image _nineSliceImage = null!;
    private Image _oversizedImage = null!;
    private bool _buttonStatesInitialized;
    private uint _completedFrames;

    /// <inheritdoc/>
    public string Name => "UI Batch";

    /// <inheritdoc/>
    public void Initialize(PlatformWindow window)
    {
        _presenter = window.Presenter;
        TextServices.Initialize();
        TextServices.FontManager.RegisterResources(Engine.ResourceManager);
        TextServices.FontManager.DefaultFont = new Font("Source Han Sans CN");
        RenderServices.Initialize(
            ClientTestApp.Current.Device,
            _presenter.MaxFramesInFlight,
            TextServices.FontManager);
        var monitor = window.Monitor ?? throw new InvalidOperationException(
            "UI scale initialization requires a current monitor.");
        UIToolkit.Initialize(
            TextServices.FontManager,
            TextServices.TextLayoutEngine,
            ClientTestApp.Current.Clipboard,
            Log.CreateLogger("UI"),
            monitor.ContentScale,
            3);

        _renderer = new UiRenderer(
            ClientTestApp.Current.Device,
            _presenter.ColorFormat,
            TextureFormat.Undefined,
            _presenter.MaxFramesInFlight,
            RenderServices.TextureTable,
            RenderServices.Images,
            RenderServices.Glyphs);
        _firstImage = CreateCheckerImage(16, 16, (240, 70, 80), (40, 205, 160));
        _secondImage = CreateCheckerImage(12, 20, (70, 125, 245), (245, 215, 70));
        _thirdImage = CreateCheckerImage(24, 16, (245, 140, 55), (90, 220, 235));
        _fourthImage = CreateCheckerImage(18, 14, (175, 95, 235), (230, 235, 245));
        _nineSliceImage = CreateNineSliceImage();
        _oversizedImage = CreateCheckerImage(1025, 1, (245, 245, 245), (35, 45, 60));
        _root = new UiBatchNode(
            _firstImage,
            _secondImage,
            _thirdImage,
            _fourthImage,
            _nineSliceImage,
            _oversizedImage);
        _menu = new GameMenu(_root);
        _uiManager = new UIManager();
        _uiManager.Surface.Scale = UiScale;
        _uiManager.Open(_menu);
        window.PreRender += (_, alpha) => PrepareFrame(alpha);
        window.Render += (_, _) => DrawFrame();
    }

    /// <inheritdoc/>
    public void Destroy()
    {
        _uiManager.Destroy();
        _renderer.Destroy();
        RenderServices.Shutdown();
        UIToolkit.Shutdown();
        TextServices.Shutdown();
    }

    private void PrepareFrame(double alpha)
    {
        _root.Dense = _completedFrames >= _presenter.MaxFramesInFlight;
        _uiManager.UpdateFrame(new Size(_presenter.Width, _presenter.Height), alpha);
        if (!_buttonStatesInitialized)
        {
            _root.EstablishButtonStates(_uiManager);
            _buttonStatesInitialized = true;
        }
    }

    private void DrawFrame()
    {
        if (!_presenter.TryBeginFrame(out var frame))
            return;

        try
        {
            RenderServices.PrepareFrame(frame.FrameSlot);
            var commandList = frame.CommandList;
            if (frame.Width == 0 || frame.Height == 0)
            {
                commandList.BeginRecording();
                commandList.PrepareForPresent(frame.ColorOutput);
                commandList.EndRecording();
            }
            else
            {
                try
                {
                    var drawCommands = _menu.CreateDrawCommandList();
                    _renderer.PrepareDraw(frame, drawCommands);
                    RenderServices.SynchronizeAfterBuild(frame.FrameSlot);
                }
                catch
                {
                    commandList.BeginRecording();
                    commandList.PrepareForPresent(frame.ColorOutput);
                    commandList.EndRecording();
                    throw;
                }

                commandList.BeginRecording();
                _renderer.DrawShadows(frame);
                commandList.BeginRendering(new RenderingDescription
                {
                    Width = frame.Width,
                    Height = frame.Height,
                    ColorAttachments =
                    [
                        new ColorAttachmentDescription(
                            frame.ColorOutput,
                            Color.FromLinear(0.015f, 0.018f, 0.024f, 1))
                    ]
                });
                _renderer.Draw(frame);
                commandList.EndRendering();
                commandList.PrepareForPresent(frame.ColorOutput);
                commandList.EndRecording();
            }
        }
        finally
        {
            _presenter.EndFrame(frame);
        }

        _completedFrames++;
    }

    private static Image CreateCheckerImage(int width, int height,
        (byte R, byte G, byte B) first, (byte R, byte G, byte B) second)
    {
        var pixels = new byte[checked(width * height * 4)];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var border = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                var color = border || (x / 4 + y / 4) % 2 == 0 ? first : second;
                var offset = (y * width + x) * 4;
                pixels[offset] = color.R;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.B;
                pixels[offset + 3] = border ? (byte)255 : (byte)180;
            }
        }

        return Image.FromRgba(pixels, width, height);
    }

    private static ImageView CreateImageView(Image source, ImageStretch stretch)
    {
        var imageView = new ImageView
        {
            Source = source,
            Stretch = stretch,
            SamplingMode = ImageSamplingMode.Nearest
        };
        return imageView;
    }

    private static Image CreateNineSliceImage()
    {
        const int size = 24;
        var colors = new (byte R, byte G, byte B)[]
        {
            (235, 70, 70),
            (245, 190, 55),
            (90, 205, 115),
            (75, 145, 235),
            (235, 235, 240),
            (155, 95, 220),
            (45, 195, 190),
            (245, 125, 55),
            (220, 85, 160)
        };
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            var row = y < 6 ? 0 : y < 18 ? 1 : 2;
            for (var x = 0; x < size; x++)
            {
                var column = x < 6 ? 0 : x < 18 ? 1 : 2;
                var color = colors[row * 3 + column];
                var offset = (y * size + x) * 4;
                pixels[offset] = color.R;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.B;
                pixels[offset + 3] = byte.MaxValue;
            }
        }

        return Image.FromRgba(pixels, size, size);
    }

    private sealed class UiBatchNode : Panel
    {
        private const double DesignWidth = 640;
        private const double DesignHeight = 900;
        private readonly Image _firstImage;
        private readonly Image _secondImage;
        private readonly Image _thirdImage;
        private readonly Image _fourthImage;
        private readonly Image _oversizedImage;
        private readonly ImageView[] _imageViews;
        private readonly Text[] _textNodes;
        private readonly TextClipPanel _textClipPanel;
        private readonly DecorationPanel _decorationPanel;
        private readonly Panel[] _brushPanels;
        private readonly ButtonPanel _buttonPanel;
        private readonly Shape[] _shapes;

        /// <summary>Creates the scene's batch of image, text and vector drawing examples.</summary>
        internal UiBatchNode(
            Image firstImage,
            Image secondImage,
            Image thirdImage,
            Image fourthImage,
            Image nineSliceImage,
            Image oversizedImage)
        {
            _firstImage = firstImage;
            _secondImage = secondImage;
            _thirdImage = thirdImage;
            _fourthImage = fourthImage;
            _oversizedImage = oversizedImage;
            _imageViews =
            [
                CreateImageView(_firstImage, ImageStretch.None),
                CreateImageView(_secondImage, ImageStretch.Fill),
                CreateImageView(_thirdImage, ImageStretch.Uniform),
                CreateImageView(_fourthImage, ImageStretch.UniformToFill)
            ];
            _textNodes =
            [
                new Text
                {
                    Content = "Dynamic glyph atlas  Aa 0123",
                    FontSize = 24,
                    TextShadow =
                        [new TextShadow(1, 1, color: Color.Black), new TextShadow(0, 0, 6, Color.CornflowerBlue)],
                    Color = Color.WhiteSmoke,
                    Wrapping = TextWrapping.NoWrap
                },
                new Text
                {
                    Content = "动态字形图集与简体中文换行",
                    FontFamily = "Missing UI Family",
                    FontWeight = FontWeight.Normal,
                    FontStyle = FontStyle.Normal,
                    FontSize = 18,
                    Color = Color.FromSrgbBytes(95, 225, 185),
                    Wrapping = TextWrapping.Wrap,
                    Alignment = TextAlignment.Center
                },
                new Text
                {
                    Content = "Right aligned\nshort line",
                    FontSize = 14,
                    Color = Color.FromSrgbBytes(245, 210, 70),
                    Wrapping = TextWrapping.NoWrap,
                    Alignment = TextAlignment.Right,
                    Opacity = 0.65
                }
            ];
            _textClipPanel = new TextClipPanel(_textNodes[1])
            {
                ClipToBounds = true,
                Background = new SolidColorBrush(25, 60, 55, 180),
                TextShadow = [new TextShadow(3, 2, 4, Color.Black)],
                BoxShadow = [new BoxShadow(0, 3, 8, color: Color.Black), new BoxShadow(0, 2, 5, inset: true)],
                Padding = new Thickness(4)
            };
            Children.Add(_imageViews[0]);
            Children.Add(_textNodes[0]);
            Children.Add(_imageViews[1]);
            Children.Add(_textClipPanel);
            Children.Add(_imageViews[2]);
            Children.Add(_textNodes[2]);
            Children.Add(_imageViews[3]);

            _decorationPanel = new DecorationPanel
            {
                Background = new SolidColorBrush(35, 150, 125, 145),
                BorderBrush = new SolidColorBrush(230, 75, 65, 185),
                BorderThickness = new Thickness(6, 10, 14, 8),
                Padding = new Thickness(8)
            };
            _decorationPanel.Children.Add(new DecorationContentNode());
            Children.Add(_decorationPanel);

            _brushPanels =
            [
                new Panel
                {
                    Background = new ImageBrush(
                        _thirdImage,
                        ImageStretch.UniformToFill,
                        ImageSamplingMode.Nearest)
                },
                new Panel
                {
                    Background = new NineSliceImageBrush(
                        nineSliceImage,
                        new ImageSlice(6),
                        ImageSamplingMode.Nearest)
                },
                new Panel
                {
                    BorderBrush = new NineSliceImageBrush(
                        nineSliceImage,
                        new ImageSlice(6),
                        ImageSamplingMode.Nearest),
                    BorderThickness = new Thickness(12, 8, 18, 10)
                },
                new Panel
                {
                    Background = new NineSliceImageBrush(
                        nineSliceImage,
                        new ImageSlice(6),
                        ImageSamplingMode.Nearest)
                }
            ];
            foreach (var brushPanel in _brushPanels)
                Children.Add(brushPanel);

            _buttonPanel = new ButtonPanel(_firstImage);
            Children.Add(_buttonPanel);
            _shapes =
            [
                new VectorPath { Data = CreateSolidArrowGeometry(), Fill = new SolidColorBrush(245, 210, 70) },
                new VectorPath
                {
                    Data = PathGeometry.Parse("M0 0 L12 12 L0 24"), Fill = null,
                    Stroke = new SolidColorBrush(90, 210, 240), StrokeThickness = 3,
                    StrokeLineJoin = StrokeLineJoin.Round
                },
                new VectorPath
                {
                    Data = PathGeometry.Parse("M0 20 C10 -15 30 55 40 20 A10 10 0 0 1 60 20"), Fill = null,
                    Stroke = new SolidColorBrush(240, 150, 80), StrokeThickness = 2
                },
                new VectorPath
                {
                    Data = PathGeometry.Parse("M0 0 H30 V30 H0 Z M8 8 H22 V22 H8 Z"), FillRule = ShapeFillRule.EvenOdd,
                    Fill = new SolidColorBrush(160, 100, 230)
                },
                new VectorPath
                {
                    Data = PathGeometry.Parse("M0 0 L30 30 M30 0 L0 30"), Fill = null,
                    Stroke = new SolidColorBrush(240, 90, 100, 128), StrokeThickness = 6,
                    StrokeLineCap = StrokeLineCap.Round
                },
                new Ellipse
                {
                    Fill = new SolidColorBrush(80, 210, 130, 180), Stroke = new SolidColorBrush(230, 245, 235),
                    StrokeThickness = 2
                }
            ];
            foreach (var shape in _shapes)
                Children.Add(shape);
        }

        internal bool Dense { get; set; }

        /// <summary>Sets up the example button states after the first layout.</summary>
        internal void EstablishButtonStates(UIManager manager) =>
            _buttonPanel.EstablishStates(manager);

        /// <inheritdoc/>
        protected override Size MeasureContent(Size availableSize)
        {
            foreach (var imageView in _imageViews)
                imageView.Measure(Size.Infinite);
            _textNodes[0].Measure(Size.Infinite);
            _textClipPanel.Measure(new Size(220, 52));
            _textNodes[2].Measure(Size.Infinite);
            _decorationPanel.Measure(Size.Infinite);
            foreach (var brushPanel in _brushPanels)
                brushPanel.Measure(Size.Infinite);
            _buttonPanel.Measure(new Size(560, 150));
            foreach (var shape in _shapes)
                shape.Measure(new Size(70, 42));

            return Size.Zero;
        }

        /// <inheritdoc/>
        protected override void ArrangeContent(Rect contentBounds)
        {
            var layoutScale = Math.Min(contentBounds.Width / DesignWidth, contentBounds.Height / DesignHeight);
            var offsetX = (contentBounds.Width - DesignWidth * layoutScale) / 2;
            var offsetY = (contentBounds.Height - DesignHeight * layoutScale) / 2;
            var imageBounds = new[]
            {
                new Rect(40, 350, 120, 90),
                new Rect(180, 350, 120, 90),
                new Rect(320, 350, 120, 90),
                new Rect(460, 350, 120, 90)
            };

            for (var index = 0; index < _imageViews.Length; index++)
                _imageViews[index].Arrange(Scale(imageBounds[index], layoutScale, offsetX, offsetY));

            _textNodes[0].Arrange(
                Scale(new Rect(50, 215, 350, 30), layoutScale, offsetX, offsetY));
            _textClipPanel.Arrange(
                Scale(new Rect(360, 188, 220, 54), layoutScale, offsetX, offsetY));
            _textNodes[2].Arrange(
                Scale(new Rect(250, 305, 350, 42), layoutScale, offsetX, offsetY));

            _decorationPanel.Arrange(
                Scale(new Rect(160, 460, 320, 70), layoutScale, offsetX, offsetY));
            var brushBounds = new[]
            {
                new Rect(40, 550, 130, 90),
                new Rect(190, 550, 130, 90),
                new Rect(340, 550, 130, 90),
                new Rect(490, 590, 100, 10)
            };
            for (var index = 0; index < _brushPanels.Length; index++)
                _brushPanels[index].Arrange(
                    Scale(brushBounds[index], layoutScale, offsetX, offsetY));
            _buttonPanel.Arrange(
                Scale(new Rect(40, 720, 560, 150), layoutScale, offsetX, offsetY));
            for (var index = 0; index < _shapes.Length; index++)
                _shapes[index].Arrange(Scale(new Rect(40 + index * 94, 660, 70, 42), layoutScale, offsetX, offsetY));
        }

        /// <inheritdoc/>
        protected override void DrawCore(DrawingContext context)
        {
            var layoutScale = Math.Min(Bounds.Width / DesignWidth, Bounds.Height / DesignHeight);
            var offsetX = (Bounds.Width - DesignWidth * layoutScale) / 2;
            var offsetY = (Bounds.Height - DesignHeight * layoutScale) / 2;

            using (context.PushClip(Scale(new Rect(40, 40, 300, 180), layoutScale, offsetX, offsetY)))
            {
                context.FillRectangle(Scale(new Rect(20, 20, 260, 150), layoutScale, offsetX, offsetY),
                    Color.FromSrgbBytes(230, 64, 80, 180));
                context.FillRectangle(Scale(new Rect(120, 70, 260, 150), layoutScale, offsetX, offsetY),
                    Color.FromSrgbBytes(40, 190, 150, 160));
                var count = Dense ? 128 : 4;
                for (var index = 0; index < count; index++)
                {
                    var x = 48 + index % 16 * 17;
                    var y = 48 + index / 16 * 17;
                    context.FillRectangle(Scale(new Rect(x, y, 12, 12), layoutScale, offsetX, offsetY),
                        Color.FromSrgbBytes(245, 210, 70, 150));
                }
            }

            using (context.PushClip(Scale(new Rect(380, 80, 220, 220), layoutScale, offsetX, offsetY)))
            {
                context.FillRectangle(Scale(new Rect(340, 40, 300, 300), layoutScale, offsetX, offsetY),
                    Color.FromSrgbBytes(70, 110, 240, 150));
                context.FillRectangle(Scale(new Rect(430, 130, 140, 140), layoutScale, offsetX, offsetY),
                    Color.FromSrgbBytes(245, 245, 245, 120));
            }

            var imagePanels = new[]
            {
                new Rect(40, 250, 120, 90),
                new Rect(180, 250, 120, 90),
                new Rect(320, 250, 120, 90),
                new Rect(460, 250, 120, 90)
            };
            foreach (var panel in imagePanels)
                context.FillRectangle(Scale(panel, layoutScale, offsetX, offsetY), Color.FromSrgbBytes(32, 36, 44));

            context.DrawImage(
                Scale(new Rect(40, 250, 120, 90), layoutScale, offsetX, offsetY),
                _firstImage,
                samplingMode: ImageSamplingMode.Linear);
            context.DrawImage(
                Scale(new Rect(180, 250, 120, 90), layoutScale, offsetX, offsetY),
                _secondImage,
                samplingMode: ImageSamplingMode.Nearest);
            context.DrawImage(
                Scale(new Rect(320, 250, 120, 90), layoutScale, offsetX, offsetY),
                _thirdImage,
                new Rect(4, 4, 8, 8),
                ImageSamplingMode.Linear);

            using (context.PushClip(Scale(new Rect(480, 260, 80, 70), layoutScale, offsetX, offsetY)))
            using (context.PushOpacity(0.65))
            {
                context.DrawImage(
                    Scale(new Rect(450, 235, 140, 120), layoutScale, offsetX, offsetY),
                    _fourthImage,
                    samplingMode: ImageSamplingMode.Nearest);
            }

            context.DrawImage(
                Scale(new Rect(40, 680, 560, 10), layoutScale, offsetX, offsetY),
                _oversizedImage,
                samplingMode: ImageSamplingMode.Linear);
        }

        private sealed class DecorationPanel : Panel
        {
        }

        private sealed class DecorationContentNode : UIElement
        {
            /// <inheritdoc/>
            protected override void DrawCore(DrawingContext context) =>
                context.FillRectangle(
                    new Rect(0, 0, Bounds.Width, Bounds.Height),
                    Color.FromSrgbBytes(245, 245, 245, 210));
        }

        private sealed class TextClipPanel : Panel
        {
            /// <summary>Creates the panel for the clipped text example.</summary>
            internal TextClipPanel(Text child) => Children.Add(child);
        }

        private sealed class ButtonPanel : Panel
        {
            private const int ColumnCount = 4;
            private readonly Button _hoverButton;
            private readonly Button _pressedButton;
            private readonly Button _focusedButton;

            /// <summary>Creates the button examples using the supplied image for icon content.</summary>
            internal ButtonPanel(Image image)
            {
                var mixed = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                mixed.Children.Add(new ImageView { Source = image, Width = 16, Height = 16 });
                mixed.Children.Add(new Text { Content = "Mix" });
                var buttons = new Button[]
                {
                    new() { Content = "Normal" },
                    new() { Content = "Hover" },
                    new() { Content = "Pressed" },
                    new() { Content = "Focused" },
                    new() { Content = "Disabled", IsEnabled = false },
                    new() { Content = mixed },
                    new() { Content = new ImageView { Source = image, Width = 16, Height = 16 } },
                    new()
                };
                _hoverButton = buttons[1];
                _pressedButton = buttons[2];
                _focusedButton = buttons[3];
                foreach (var button in buttons)
                    Children.Add(button);
            }

            /// <summary>Applies hover, press and focus to the corresponding buttons.</summary>
            internal void EstablishStates(UIManager manager)
            {
                var pressedCenter = GetOutputCenter(_pressedButton);
                manager.Windows.ProcessPointerMoved(pressedCenter);
                manager.Windows.ProcessPointerPressed(
                    pressedCenter,
                    MouseButton.Left,
                    KeyModifiers.None);
                _ = _focusedButton.Focus();
                manager.Windows.ProcessPointerMoved(GetOutputCenter(_hoverButton));
            }

            /// <inheritdoc/>
            protected override Size MeasureContent(Size availableSize)
            {
                var (cellSize, _, _) = GetGridMetrics(availableSize);
                foreach (var child in Children)
                    child.Measure(cellSize);
                return availableSize;
            }

            /// <inheritdoc/>
            protected override void ArrangeContent(Rect contentBounds)
            {
                var (cellSize, columnSpacing, rowSpacing) = GetGridMetrics(
                    new Size(contentBounds.Width, contentBounds.Height));
                for (var index = 0; index < Children.Count; index++)
                {
                    var column = index % ColumnCount;
                    var row = index / ColumnCount;
                    Children[index].Arrange(new Rect(
                        contentBounds.X + column * (cellSize.Width + columnSpacing),
                        contentBounds.Y + row * (cellSize.Height + rowSpacing),
                        cellSize));
                }
            }

            private static (Size CellSize, double ColumnSpacing, double RowSpacing) GetGridMetrics(
                Size availableSize)
            {
                var columnSpacing = availableSize.Width / 56;
                var rowSpacing = availableSize.Height * 0.08;
                return (
                    new Size(
                        (availableSize.Width - (ColumnCount - 1) * columnSpacing) / ColumnCount,
                        (availableSize.Height - rowSpacing) / 2),
                    columnSpacing,
                    rowSpacing);
            }

            private static Point GetOutputCenter(Button button)
            {
                var logicalCenter = button.LocalToWindow(new Point(
                    button.Bounds.Width / 2,
                    button.Bounds.Height / 2));
                var scale = button.Window!.Scale;
                return new Point(logicalCenter.X * scale, logicalCenter.Y * scale);
            }
        }

        private static PathGeometry CreateSolidArrowGeometry() =>
            new PathBuilder()
                .MoveTo(new Point(0, 0))
                .LineTo(new Point(12, 12))
                .LineTo(new Point(0, 24))
                .Close()
                .Build();

        private static Rect Scale(Rect rect, double layoutScale, double offsetX, double offsetY) =>
            new(
                offsetX + rect.X * layoutScale,
                offsetY + rect.Y * layoutScale,
                rect.Width * layoutScale,
                rect.Height * layoutScale);
    }
}