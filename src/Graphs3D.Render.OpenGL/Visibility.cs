using OpenTK.Graphics.OpenGL4;

namespace Graphs3D.Render.OpenGL;

public enum Culling { Auto, On, Off }

/// <summary>Stable GPU filtering and indirect draw counts. No CPU round trip in the render loop.</summary>
internal sealed class Visibility : IDisposable
{
    private readonly GpuProgram filter = new("cull.comp");
    private readonly PrefixScan scan = new();
    private readonly Storage masks, counts, visible;
    private readonly Storage commands = Storage.Allocate(12 * sizeof(uint));
    private readonly int groups;

    public Visibility(Scene scene, GraphStyle style, bool growing, float fade)
    {
        int n = scene.Points.Length, m = scene.Links.Length;
        int nodeGroups = (n + 127) / 128;
        groups = nodeGroups + (m + 127) / 128;
        masks = Storage.Allocate(groups * 16);
        counts = Storage.Allocate(PrefixScan.BytesFor(groups));
        visible = Storage.Allocate((n / 4 + m / 4) * sizeof(int));
        filter.Set("nodeCount", n);
        filter.Set("linkCount", m);
        filter.Set("nodeGroups", nodeGroups);
        filter.Set("groupCount", groups);
        filter.Set("nodeScale", style.NodeScale);
        filter.Set("growing", growing ? 1 : 0);
        filter.Set("fadeSeconds", fade);
    }

    public long Bytes => masks.Bytes + counts.Bytes + visible.Bytes + commands.Bytes + scan.ScratchBytes;

    public void Build(Camera camera, StillOptions options, Scene scene, Storage points, Storage links)
    {
        camera.Apply(filter, options, scene);
        masks.Bind(4);
        counts.Bind(5);
        commands.Bind(6);
        visible.Bind(7);
        int x = Math.Min(32768, groups), y = (groups + x - 1) / x;
        filter.Set("scatter", 0);
        GL.DispatchCompute(x, y, 1);
        GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit);
        scan.Run(counts, groups);
        points.Bind(0);
        links.Bind(1);
        filter.Use();
        filter.Set("scatter", 1);
        GL.DispatchCompute(x, y, 1);
        GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit | MemoryBarrierFlags.CommandBarrierBit);
        commands.BindIndirect();
    }

    public void ReadCounts(FrameStats sample)
    {
        GL.MemoryBarrier(MemoryBarrierFlags.BufferUpdateBarrierBit);
        var data = new int[12];
        commands.Read(data);
        sample.Nodes = data[1];
        sample.Links = data[5];
        sample.KeptNodes = data[8];
        sample.KeptLinks = data[9];
    }

    public void Dispose()
    {
        commands.Dispose();
        masks.Dispose();
        counts.Dispose();
        visible.Dispose();
        scan.Dispose();
        filter.Dispose();
    }
}
