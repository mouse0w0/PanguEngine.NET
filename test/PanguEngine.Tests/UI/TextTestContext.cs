using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PanguEngine.Graphics.Text;

namespace PanguEngine.Tests.UI;

internal sealed class TextTestContext : UIToolkitTestContext
{
    private const string SourceFamily = "Source Han Sans CN";

    private static readonly string FontPath = Path.Combine(
        AppContext.BaseDirectory,
        "Assets",
        "Fonts",
        "SourceHanSansCN-Regular.otf");

    internal TextTestContext()
        : this(NullLogger.Instance)
    {
    }

    internal TextTestContext(ILogger logger)
        : base(logger)
    {
        try
        {
            using var stream = File.OpenRead(FontPath);
            var font = Assert.Single(FontManager.Register(stream, 0));
            FontManager.DefaultFont = font;
            DefaultFace = FontManager.Match(font);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal FontFace DefaultFace { get; }

    internal Font RegisterAlias(string familyName = "Testxx Han Sans CN")
    {
        var data = File.ReadAllBytes(FontPath);
        var source = Encoding.BigEndianUnicode.GetBytes(SourceFamily);
        var target = Encoding.BigEndianUnicode.GetBytes(familyName);
        Assert.Equal(source.Length, target.Length);
        var replacements = 0;
        for (var index = 0; index <= data.Length - source.Length; index++)
        {
            if (!data.AsSpan(index, source.Length).SequenceEqual(source))
                continue;
            target.CopyTo(data, index);
            replacements++;
            index += source.Length - 1;
        }

        Assert.NotEqual(0, replacements);

        using var stream = new MemoryStream(data, writable: false);
        return Assert.Single(FontManager.Register(stream, 0));
    }
}
