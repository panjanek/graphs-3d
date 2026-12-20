using OpenTK.Graphics.OpenGL4;

namespace Graphs3D.Render.OpenGL;

/// <summary>In-place inclusive prefix sum of up to 1024² unsigned counts. One workgroup per 1024.</summary>
internal sealed class PrefixScan : IDisposable
{
    private const int Block = 1024;
    private readonly GpuProgram scan = new("scan.comp");
    private readonly Storage sums = Storage.Allocate(Block * sizeof(uint));

    public static int BytesFor(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Block * Block);
        return (count + Block - 1) / Block * Block * sizeof(uint);
    }

    public int ScratchBytes => sums.Bytes;

    // The calling pass must rebind slots 0 and 1 after the scan.
    public void Run(Storage counts, int count)
    {
        int blocks = BytesFor(count) / (Block * sizeof(uint));
        counts.Bind(0);
        sums.Bind(1);
        scan.Use();
        Dispatch(0, blocks);
        if (blocks == 1) return;
        Dispatch(1, 1);
        Dispatch(2, blocks - 1);

        void Dispatch(int phase, int groups)
        {
            scan.Set("phase", phase);
            GL.DispatchCompute(groups, 1, 1);
            GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit);
        }
    }

    public void Dispose()
    {
        sums.Dispose();
        scan.Dispose();
    }
}
