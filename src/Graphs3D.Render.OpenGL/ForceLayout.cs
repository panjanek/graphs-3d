using System.Numerics;
using Graphs3D.Core;
using OpenTK.Graphics.OpenGL4;

namespace Graphs3D.Render.OpenGL;

public static class ForceLayout
{
    // Wrap an unbounded grid into a fixed number of buckets. A stencil must
    // never visit the same bucket twice, even on a tiny graph.
    internal static (int Count, int Row, int Plane) Grid(int count)
    {
        int bins = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(64, (count + 1) / 2));
        int bits = BitOperations.Log2((uint)bins);
        return (bins, 1 << ((bits + 2) / 3), 1 << (bits - bits / 3));
    }

    public static Scene Bake<TState, TMove>(GameGraph<TState, TMove> graph, int seed, int iterations,
        CancellationToken token = default, RenderStats? stats = null, float routeSpacing = 0)
    {
        var scene = Scene.Prepare(graph, seed);
        int[]? origins = null;
        if (routeSpacing > 0)
        {
            origins = scene.RouteBranches().Origin;
            float middle = (scene.Route.Length - 1) * .5f;
            // Shift whole branches together and preserve the seeded local scatter.
            var shifts = scene.Route.Select((id, i) => (i - middle) * routeSpacing - scene.Points[id].X).ToArray();
            for (int i = 0; i < origins.Length; i++) scene.Points[i].X += shifts[origins[i]];
        }
        int count = scene.Points.Length;
        var offsets = new int[count + 1];
        foreach (var (a, b) in scene.Links)
        {
            offsets[a + 1]++;
            offsets[b + 1]++;
        }
        for (int i = 1; i < offsets.Length; i++) offsets[i] += offsets[i - 1];
        var cursor = (int[])offsets.Clone();
        var indices = new int[scene.Links.Length * 2];
        foreach (var (a, b) in scene.Links)
        {
            indices[cursor[a]++] = b;
            indices[cursor[b]++] = a;
        }

        using var grid = new GpuProgram("layout.comp");
        using var points = Storage.Upload(scene.Points);
        using var anchors = origins == null ? null : Storage.Upload(origins);
        using var velocities = Storage.Allocate(points.Bytes);
        velocities.Clear();
        using var starts = Storage.Upload(offsets);
        using var neighbors = Storage.Upload(indices);
        var (buckets, row, plane) = Grid(count);
        using var scan = new PrefixScan();
        using var bins = Storage.Allocate(PrefixScan.BytesFor(buckets));
        using var sorted = Storage.Allocate(points.Bytes);
        using var peaks = Storage.Allocate(stats == null ? 4 : iterations * 4);
        peaks.Clear();
        if (stats != null)
        {
            stats.Bins = buckets;
            stats.LayoutBufferBytes = 3L * points.Bytes + starts.Bytes + neighbors.Bytes
                + bins.Bytes + scan.ScratchBytes + peaks.Bytes + (anchors?.Bytes ?? 0);
        }

        grid.Use();
        grid.Set("count", count);
        grid.Set("mask", buckets - 1);
        grid.Set("row", row);
        grid.Set("plane", plane);
        grid.Set("routeSpacing", routeSpacing);
        grid.Set("middle", (scene.Route.Length - 1) * .5f);
        velocities.Bind(2);
        starts.Bind(3);
        neighbors.Bind(4);
        bins.Bind(5);
        sorted.Bind(6);
        peaks.Bind(7);
        int groups = (count + 127) / 128;
        const MemoryBarrierFlags barrier = MemoryBarrierFlags.ShaderStorageBarrierBit | MemoryBarrierFlags.BufferUpdateBarrierBit;
        using var timer = stats == null ? null : new GpuClock();
        for (int i = 0; i < iterations; i++)
        {
            token.ThrowIfCancellationRequested();
            grid.Use();
            points.Bind(0);
            bins.Clear();
            grid.Set("iteration", stats == null ? -1 : i);
            grid.Set("phase", 0);
            GL.DispatchCompute(groups, 1, 1);
            GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit);
            scan.Run(bins, buckets);
            grid.Use();
            points.Bind(0);
            anchors?.Bind(1);
            grid.Set("phase", 1);
            GL.DispatchCompute(groups, 1, 1);
            GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit);
            timer?.Mark("grid");
            grid.Set("phase", 2);
            grid.Set("cool", (float)i / iterations);
            GL.DispatchCompute(groups, 1, 1);
            GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit);
            // Integrate only after all spring forces have read the old positions.
            grid.Set("phase", 3);
            GL.DispatchCompute(groups, 1, 1);
            GL.MemoryBarrier(barrier);
            timer?.Mark("force");
        }

        points.Read(scene.Points);
        timer?.Resolve(stats!.LayoutGpuMs);
        if (stats != null)
        {
            stats.MaxBinOccupancy = new int[iterations];
            peaks.Read(stats.MaxBinOccupancy);
        }
        var error = GL.GetError();
        if (error != ErrorCode.NoError)
            throw new InvalidOperationException($"Layout failed ({error}).");
        if (scene.Points.Any(p => !float.IsFinite(p.LengthSquared)))
            throw new InvalidOperationException("The graph layout produced a non-finite position.");
        return scene;
    }
}
