using System.Numerics;

namespace Graphs3D.Core.Sokoban;

/// <summary>Immutable bitset. All bundled boards fit in the inline word.</summary>
public readonly record struct CellSet
{
    private readonly UInt128 bits;
    private readonly BigInteger extra;

    private CellSet(UInt128 bits, BigInteger extra) => (this.bits, this.extra) = (bits, extra);

    public bool IsEmpty => bits == 0 && extra.IsZero;
    public int Count => (int)UInt128.PopCount(bits) + (int)BigInteger.PopCount(extra);

    internal int First => bits != 0 ? (int)UInt128.TrailingZeroCount(bits)
        : !extra.IsZero ? 128 + (int)BigInteger.TrailingZeroCount(extra)
        : throw new InvalidOperationException("Empty cell set.");

    public bool Contains(int id) => id >= 0 && (id < 128
        ? (bits & (UInt128.One << id)) != 0
        : !((extra >> (id - 128)) & BigInteger.One).IsZero);

    internal CellSet Add(int id) => id < 128
        ? new(bits | (UInt128.One << id), extra)
        : new(bits, extra | (BigInteger.One << (id - 128)));

    internal CellSet Remove(int id) => id < 128
        ? new(bits & ~(UInt128.One << id), extra)
        : new(bits, extra & ~(BigInteger.One << (id - 128)));

    internal CellSet Intersect(CellSet other) => new(bits & other.bits, extra & other.extra);

    public IEnumerable<int> Indices()
    {
        for (var cells = this; !cells.IsEmpty; cells = cells.Remove(cells.First))
            yield return cells.First;
    }
}
