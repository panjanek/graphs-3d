using System.Numerics;
using Graphs3D.Core;
using OpenTK.Graphics.OpenGL4;
using Vector4 = OpenTK.Mathematics.Vector4;

namespace Graphs3D.Render.OpenGL;

public static class ForceLayout
{
    public static Scene Bake<TState, TMove>(GameGraph<TState, TMove> graph, int seed, int iterations,
        CancellationToken token = default)
    {
        var scene = Scene.Prepare(graph, seed);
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
        using var first = Storage.Upload(scene.Points);
        using var second = Storage.Upload(new Vector4[count]);
        using var velocities = Storage.Upload(new Vector4[count]);
        using var starts = Storage.Upload(offsets);
        using var neighbors = Storage.Upload(indices);
        int buckets = (int)BitOperations.RoundUpToPowerOf2((uint)count * 2);
        using var heads = Storage.Upload(new int[buckets]);
        using var links = Storage.Upload(new int[count]);

        grid.Use();
        grid.Set("count", count);
        grid.Set("mask", buckets - 1);
        velocities.Bind(2);
        starts.Bind(3);
        neighbors.Bind(4);
        heads.Bind(5);
        links.Bind(6);
        var read = first;
        var write = second;
        int groups = (count + 127) / 128;
        const MemoryBarrierFlags barrier = MemoryBarrierFlags.ShaderStorageBarrierBit | MemoryBarrierFlags.BufferUpdateBarrierBit;
        for (int i = 0; i < iterations; i++)
        {
            token.ThrowIfCancellationRequested();
            read.Bind(0);
            write.Bind(1);
            heads.Clear();
            grid.Set("buildGrid", 1);
            GL.DispatchCompute(groups, 1, 1);
            GL.MemoryBarrier(MemoryBarrierFlags.ShaderStorageBarrierBit);
            grid.Set("buildGrid", 0);
            grid.Set("cool", (float)i / iterations);
            GL.DispatchCompute(groups, 1, 1);
            GL.MemoryBarrier(barrier);
            (read, write) = (write, read);
        }

        read.Read(scene.Points);
        var error = GL.GetError();
        if (error != ErrorCode.NoError)
            throw new InvalidOperationException($"Layout failed ({error}).");
        if (scene.Points.Any(p => !float.IsFinite(p.LengthSquared)))
            throw new InvalidOperationException("The graph layout produced a non-finite position.");
        return scene;
    }
}
