using System.Buffers;

namespace PanguEngine.Client.Rendering.World;

internal static class LightPropagation
{
    private static readonly (int X, int Y, int Z)[] Directions =
    [
        (1, 0, 0),
        (-1, 0, 0),
        (0, 1, 0),
        (0, -1, 0),
        (0, 0, 1),
        (0, 0, -1)
    ];

    internal static ushort[] Recompute(
        LightWorkRegion region,
        LightPropagationQueue queue,
        out LightBoundaryFlags incompleteBoundaries,
        CancellationToken cancellationToken = default)
    {
        var values = ArrayPool<ushort>.Shared.Rent(region.Volume);
        queue.Clear();
        incompleteBoundaries = LightBoundaryFlags.None;
        try
        {
            SeedSky(region, values, ref incompleteBoundaries, cancellationToken);
            SeedSources(region, values, queue, cancellationToken);
            Spread(region, values, queue, cancellationToken);
            return values;
        }
        catch
        {
            ArrayPool<ushort>.Shared.Return(values);
            throw;
        }
    }

    private static void SeedSources(
        LightWorkRegion region,
        ushort[] values,
        LightPropagationQueue queue,
        CancellationToken cancellationToken)
    {
        for (var y = 0; y < region.SizeY; y++)
        for (var z = 0; z < region.SizeZ; z++)
        for (var x = 0; x < region.SizeX; x++)
        {
            var index = region.GetIndex(x, y, z);
            if ((index & 4095) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var properties = region.GetProperties(x, y, z, out var loaded);
            if (!loaded)
                continue;
            var sky = ChunkLightStorage.Sky(values[index]);
            var receivesSky = sky == 0 && properties.AllowsSkyLight && TouchesDirectSky(region, values, x, y, z);
            if (!receivesSky && properties.EmissionRed == 0
                             && properties.EmissionGreen == 0 && properties.EmissionBlue == 0)
                continue;
            values[index] = ChunkLightStorage.Pack(
                receivesSky ? (byte)14 : sky,
                properties.EmissionRed,
                properties.EmissionGreen,
                properties.EmissionBlue);
            queue.Enqueue(index);
        }
    }

    private static bool TouchesDirectSky(LightWorkRegion region, ushort[] values, int x, int y, int z)
    {
        var index = region.GetIndex(x, y, z);
        return (x > 0 && ChunkLightStorage.Sky(values[index - 1]) == 15)
               || (x + 1 < region.SizeX && ChunkLightStorage.Sky(values[index + 1]) == 15)
               || (z > 0 && ChunkLightStorage.Sky(values[index - region.SizeX]) == 15)
               || (z + 1 < region.SizeZ && ChunkLightStorage.Sky(values[index + region.SizeX]) == 15)
               || (y > 0 && ChunkLightStorage.Sky(values[index - region.SizeX * region.SizeZ]) == 15);
    }

    private static void SeedSky(
        LightWorkRegion region,
        ushort[] values,
        ref LightBoundaryFlags incompleteBoundaries,
        CancellationToken cancellationToken)
    {
        for (var z = 0; z < region.SizeZ; z++)
        for (var x = 0; x < region.SizeX; x++)
        {
            if (x == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var exposed = true;
            for (var y = region.SizeY - 1; y >= 0; y--)
            {
                var properties = region.GetProperties(x, y, z, out var loaded);
                if (!loaded)
                {
                    // Missing sky cells are direct inputs even when a taller neighboring column is in this batch.
                    exposed = properties.AllowsSkyLight;
                    if (!exposed)
                        incompleteBoundaries |= LightBoundaryFlags.SkyTop;
                }

                exposed &= properties.AllowsSkyLight;
                values[region.GetIndex(x, y, z)] = exposed ? ChunkLightStorage.Pack(15, 0, 0, 0) : (ushort)0;
            }
        }
    }

    private static void Spread(
        LightWorkRegion region,
        ushort[] values,
        LightPropagationQueue queue,
        CancellationToken cancellationToken)
    {
        var processed = 0;
        while (queue.TryDequeue(out var currentIndex))
        {
            if ((processed++ & 4095) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var currentValue = values[currentIndex];
            var row = currentIndex / region.SizeX;
            var currentX = currentIndex % region.SizeX;
            var currentY = row / region.SizeZ;
            var currentZ = row % region.SizeZ;
            foreach (var direction in Directions)
            {
                var x = currentX + direction.X;
                var y = currentY + direction.Y;
                var z = currentZ + direction.Z;
                if ((uint)x >= region.SizeX || (uint)y >= region.SizeY || (uint)z >= region.SizeZ)
                    continue;
                var properties = region.GetProperties(x, y, z);
                if (!properties.AllowsSkyLight && !properties.AllowsBlockLight)
                    continue;
                var index = region.GetIndex(x, y, z);
                var oldValue = values[index];
                var sky = ChunkLightStorage.Sky(oldValue);
                if (properties.AllowsSkyLight && ChunkLightStorage.Sky(currentValue) > 0)
                {
                    var candidate = ChunkLightStorage.Sky(currentValue)
                                    - (direction.Y < 0 ? 0 : 1);
                    if (candidate > sky)
                        sky = (byte)candidate;
                }

                var red = ChunkLightStorage.Red(oldValue);
                var green = ChunkLightStorage.Green(oldValue);
                var blue = ChunkLightStorage.Blue(oldValue);
                if (properties.AllowsBlockLight)
                {
                    red = Math.Max(red, Decrement(ChunkLightStorage.Red(currentValue)));
                    green = Math.Max(green, Decrement(ChunkLightStorage.Green(currentValue)));
                    blue = Math.Max(blue, Decrement(ChunkLightStorage.Blue(currentValue)));
                }

                var next = ChunkLightStorage.Pack(sky, red, green, blue);
                if (next == oldValue)
                    continue;
                values[index] = next;
                queue.Enqueue(index);
            }
        }
    }

    private static byte Decrement(byte value) => value == 0 ? (byte)0 : (byte)(value - 1);
}

internal sealed class LightPropagationQueue : IDisposable
{
    private int[] _items = ArrayPool<int>.Shared.Rent(256);
    private int _head;
    private int _tail;
    private int _count;

    internal void Clear()
    {
        _head = 0;
        _tail = 0;
        _count = 0;
    }

    internal void Enqueue(int item)
    {
        if (_count == _items.Length)
            Grow();
        _items[_tail++] = item;
        if (_tail == _items.Length)
            _tail = 0;
        _count++;
    }

    internal bool TryDequeue(out int item)
    {
        if (_count == 0)
        {
            item = default;
            return false;
        }

        item = _items[_head++];
        if (_head == _items.Length)
            _head = 0;
        _count--;
        return true;
    }

    public void Dispose()
    {
        ArrayPool<int>.Shared.Return(_items);
        _items = [];
        Clear();
    }

    private void Grow()
    {
        var items = ArrayPool<int>.Shared.Rent(checked(_items.Length * 2));
        _items.AsSpan(_head).CopyTo(items);
        _items.AsSpan(0, _head).CopyTo(items.AsSpan(_items.Length - _head));
        ArrayPool<int>.Shared.Return(_items);
        _tail = _count;
        _head = 0;
        _items = items;
    }
}