using System.Text;

namespace PanguEngine.Chat;

internal sealed record ChatMessage(MessageCategory Category, string Text)
{
    internal const int MaxInputBytes = 1024;
    internal const int MaxTextBytes = 2048;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static bool IsValidText(string text, int maxBytes)
    {
        if (text.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029'))
            return false;

        try
        {
            return Utf8.GetByteCount(text) <= maxBytes;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
