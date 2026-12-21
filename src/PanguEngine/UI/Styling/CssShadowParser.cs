using PanguEngine.Graphics;

namespace PanguEngine.UI.Styling;

internal static class CssShadowParser
{
    internal static IReadOnlyList<TextShadow> ParseText(string value)
    {
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
            return Array.Empty<TextShadow>();

        var result = new List<TextShadow>();
        var position = 0;
        while (position <= value.Length)
        {
            var layer = ReadLayer(value, ref position, box: false);
            result.Add(new TextShadow(layer.X, layer.Y, layer.Blur, layer.Color));
        }
        return result;
    }

    internal static IReadOnlyList<BoxShadow> ParseBox(string value)
    {
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
            return Array.Empty<BoxShadow>();

        var result = new List<BoxShadow>();
        var position = 0;
        while (position <= value.Length)
        {
            var layer = ReadLayer(value, ref position, box: true);
            result.Add(new BoxShadow(layer.X, layer.Y, layer.Blur, layer.Spread, layer.Color, layer.Inset));
        }
        return result;
    }

    private static (double X, double Y, double Blur, double Spread, Color? Color, bool Inset) ReadLayer(
        string value, ref int position, bool box)
    {
        Span<double> lengths = stackalloc double[4];
        var count = 0;
        var lengthsEnded = false;
        Color? color = null;
        var inset = false;
        while (position < value.Length && value[position] != ',')
        {
            if (char.IsWhiteSpace(value[position]))
            {
                position++;
                continue;
            }

            var start = position;
            var depth = 0;
            while (position < value.Length)
            {
                var ch = value[position];
                if (depth == 0 && (ch == ',' || char.IsWhiteSpace(ch)))
                    break;
                if (ch == '(')
                    depth++;
                else if (ch == ')')
                    depth--;
                position++;
            }

            var token = value[start..position];
            if (token[0] is '+' or '-' or '.' or >= '0' and <= '9')
            {
                if (lengthsEnded || count == (box ? 4 : 3))
                    throw new FormatException("Shadow lengths must form a single group of the expected size.");
                lengths[count++] = CssValueConverters.ParseLength(token);
                continue;
            }

            lengthsEnded = count != 0;
            if (token.Equals("inset", StringComparison.OrdinalIgnoreCase))
            {
                if (!box || inset)
                    throw new FormatException("Only box shadows accept a single inset keyword.");
                inset = true;
            }
            else if (color is null)
                color = CssValueConverters.ParseColor(token);
            else
                throw new FormatException("A shadow can have only one color.");
        }

        if (count < 2)
            throw new FormatException("A shadow requires a horizontal and a vertical offset.");
        position++;
        return (lengths[0], lengths[1], count >= 3 ? lengths[2] : 0, count == 4 ? lengths[3] : 0, color, inset);
    }
}
