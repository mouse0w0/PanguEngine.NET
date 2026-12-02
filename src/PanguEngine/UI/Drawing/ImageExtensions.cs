using PanguEngine.Graphics;

namespace PanguEngine.UI.Drawing;

internal static class ImageExtensions
{
    extension(Image image)
    {
        internal Rect FullSourceRect => new(0, 0, image.PixelWidth, image.PixelHeight);

        internal bool ContainsSourceRect(Rect rect) =>
            rect.X >= 0 && rect.Y >= 0 &&
            rect.X <= image.PixelWidth && rect.Y <= image.PixelHeight &&
            rect.Width <= image.PixelWidth - rect.X &&
            rect.Height <= image.PixelHeight - rect.Y;
    }
}