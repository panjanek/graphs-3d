namespace Graphs3D.Render.OpenGL;

/// <summary>Two 16-bit low words per link. Larger scenes use one extra byte per link
/// with the high nibbles of each ID. The CLI's one million positions fit in 20 bits.</summary>
internal static class PackedLinks
{
    internal static uint[] Encode(int nodes, Link[] links)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(nodes, 1 << 20);
        bool wide = nodes > 65536;
        var packed = new uint[links.Length + (wide ? (links.Length + 3) / 4 : 0)];
        for (int i = 0; i < links.Length; i++)
        {
            var (a, b) = links[i];
            packed[i] = (uint)a & 65535u | (uint)b << 16;
            if (!wide) continue;
            uint high = (uint)a >> 16 | ((uint)b >> 16) << 4;
            packed[links.Length + i / 4] |= high << (8 * (i % 4));
        }
        return packed;
    }
}
