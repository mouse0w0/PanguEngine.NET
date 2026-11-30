using System.Globalization;

namespace PanguEngine.Graphics.Text;

internal sealed class TextCaretMap
{
    internal readonly record struct Stop(int Index, double X);

    private readonly Stop[][] _lines;

    internal TextCaretMap(string text, TextLayout layout)
    {
        Layout = layout;
        var elements = StringInfo.ParseCombiningCharacters(text);
        _lines = new Stop[layout.Lines.Count][];
        for (var lineIndex = 0; lineIndex < _lines.Length; lineIndex++)
        {
            var line = layout.Lines[lineIndex];
            if (text.Length == 0)
            {
                _lines[lineIndex] = [new Stop(0, 0)];
                continue;
            }
            var positions = new SortedDictionary<int, double>();
            foreach (var glyph in line.GlyphRuns.SelectMany(run => run.Glyphs))
            {
                if (!positions.TryGetValue(glyph.Cluster, out var x) || glyph.X < x)
                    positions[glyph.Cluster] = glyph.X;
            }
            var end = line.Start + line.Length;
            positions[line.Start] = line.X;
            positions[end] = line.X + line.Width;
            var clusters = positions.Keys.ToArray();
            var coordinates = positions.Values.ToArray();
            var indices = elements.Where(index => index >= line.Start && index < end).Append(end).ToArray();
            var stops = new Stop[indices.Length];
            for (var index = 0; index < indices.Length; index++)
            {
                var source = indices[index];
                var cluster = Array.BinarySearch(clusters, source);
                double x;
                if (cluster >= 0)
                    x = coordinates[cluster];
                else
                {
                    var upper = ~cluster;
                    var lower = upper - 1;
                    var first = Array.BinarySearch(indices, clusters[lower]);
                    var last = Array.BinarySearch(indices, clusters[upper]);
                    if (first < 0)
                        first = ~first;
                    if (last < 0)
                        last = ~last;
                    x = coordinates[lower] + (coordinates[upper] - coordinates[lower]) *
                        (index - first) / (last - first);
                }
                stops[index] = new Stop(source, index == 0 ? x : Math.Max(stops[index - 1].X, x));
            }
            _lines[lineIndex] = stops;
        }
    }

    internal TextLayout Layout { get; }
    internal IReadOnlyList<Stop> GetStops(int line) => _lines[line];

    internal int GetLineIndex(int index, bool previousSide = false)
    {
        for (var line = 0; line < _lines.Length; line++)
        {
            var stops = _lines[line];
            if (index < stops[^1].Index || index == stops[^1].Index &&
                (previousSide || line == _lines.Length - 1 || _lines[line + 1][0].Index != index))
                return line;
        }
        return _lines.Length - 1;
    }

    internal double GetX(int line, int index)
    {
        var stops = _lines[line];
        var low = 0;
        var high = stops.Length - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (stops[middle].Index < index)
                low = middle + 1;
            else
                high = middle;
        }
        return stops[low].X;
    }

    internal Stop HitTest(int line, double x)
    {
        var stops = _lines[line];
        for (var index = 1; index < stops.Length; index++)
        {
            if (x < (stops[index - 1].X + stops[index].X) / 2)
                return stops[index - 1];
        }
        return stops[^1];
    }

    internal int HitTestLine(double y)
    {
        for (var index = 0; index < Layout.Lines.Count; index++)
        {
            var line = Layout.Lines[index];
            if (y < line.Y + line.Height)
                return index;
        }
        return Layout.Lines.Count - 1;
    }
}
