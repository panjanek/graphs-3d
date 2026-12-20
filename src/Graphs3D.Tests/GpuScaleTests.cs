using Graphs3D.Core;
using Graphs3D.Render.OpenGL;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Desktop;

namespace Graphs3D.Tests;

public class GpuScaleTests
{
    [Test, Explicit("Requires a desktop OpenGL 4.5 driver"), NonParallelizable, Platform("Win")]
    public void ScanLayoutAndIndirectDrawing()
    {
        // NUnit owns the main thread. Keep the Windows GL context and every
        // command, including disposal, on the same test worker.
        bool check = GLFWProvider.CheckForMainThread;
        try
        {
            GLFWProvider.CheckForMainThread = false;
            using var context = new OffscreenContext();
            CompareScan();
            CompareForces();
            CheckRouteSpacing();
            CompareCulling();
            CompareCulling(GraphStyle.Signal with { NodeOpacity = .25f, DeadOpacity = .7f });
            CheckCrossLinkFade();
            CheckAlternatives();
            CheckLiveSeeks();
            CompareDenseFallback();
        }
        finally { GLFWProvider.CheckForMainThread = check; }
    }

    private static void CompareScan()
    {
        using var scan = new PrefixScan();
        foreach (int n in new[] { 1, 1024, 1025, 32831, 524288 })
        {
            var data = new uint[PrefixScan.BytesFor(n) / 4];
            for (int i = 0; i < n; i++) data[i] = (uint)(i % 7);
            using var storage = Storage.Upload(data);
            scan.Run(storage, n);
            GL.MemoryBarrier(MemoryBarrierFlags.BufferUpdateBarrierBit);
            storage.Read(data);
            uint sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += (uint)(i % 7);
                if (data[i] != sum) Assert.Fail($"Scan({n}) at {i}: expected {sum}, got {data[i]}");
            }
        }
    }

    private static void CompareForces()
    {
        // A chain long enough to wrap the grid. Check the first step
        // against direct, unbinned all-pairs repulsion on the CPU.
        const int n = 2311;
        var graph = new GameGraph<int, int>(Enumerable.Range(0, n).Select(i =>
            new GraphNode<int>(i, i, false, Reachability.Reachable)).ToArray(),
            Enumerable.Range(1, n - 1).Select(i => new Edge<int>(i - 1, i, i)).ToArray(), [0]);
        var points = Scene.Prepare(graph, 11).Points;
        var stats = new RenderStats();
        var result = ForceLayout.Bake(graph, 11, 1, stats: stats);
        Assert.That(stats.MaxBinOccupancy[0], Is.Positive);
        for (int i = 0; i < n; i += 13)
        {
            var p = points[i].Xyz;
            Vector3 spring = default, repel = default;
            int degree = 0;
            for (int j = 0; j < n; j++)
            {
                var d = p - points[j].Xyz;
                if (Math.Abs(j - i) == 1)
                {
                    degree++;
                    spring -= d * (1 - .9f / Math.Max(.001f, d.Length));
                }
                if (d.LengthSquared >= 2.15f * 2.15f) continue;
                float inv = 1 / MathF.Sqrt(d.LengthSquared + .022f);
                repel += d * (inv * inv * inv - .1f);
            }
            var v = (spring + repel * .235f) * (.11f / MathF.Sqrt(degree));
            v *= Math.Min(1, .32f / Math.Max(.0001f, v.Length));
            Assert.That((p + v - result.Points[i].Xyz).Length, Is.LessThan(.0001f), $"Node {i}");
            Assert.That(result.Points[i].W, Is.EqualTo(points[i].W));
        }
    }

    private static void CheckRouteSpacing()
    {
        const int n = 40;
        var graph = new GameGraph<int, int>(Enumerable.Range(0, n).Select(i =>
            new GraphNode<int>(i, i, false, Reachability.Reachable)).ToArray(),
            Enumerable.Range(1, n - 1).Select(i => new Edge<int>(i - 1, i, i)).ToArray(),
            Enumerable.Range(0, n).ToArray());
        var scene = ForceLayout.Bake(graph, 11, 80, routeSpacing: 1.25f);
        Assert.That(scene.Points.All(p => float.IsFinite(p.Length)), Is.True);
        Assert.That(scene.Points[^1].X - scene.Points[0].X, Is.GreaterThan(n));
    }

    private static void CompareCulling(GraphStyle? style = null)
    {
        // Empty background, a link crossing the view with neither endpoint
        // visible, a near-plane crossing and a partial final workgroup.
        var points = Enumerable.Repeat(new Vector4(120, 0, 0, 0), 65559).ToArray();
        points[0] = new(0, 0, 0, 1);
        points[1] = new(-6, 0, 0, 2);
        points[2] = new(-10, .4f, 0, -1);
        points[65538] = new(10, .4f, 0, -1);
        points[65539] = new(0, .35f, 6, 0);
        points[65540] = new(.4f, .35f, 0, 0);
        points[65541] = new(.4f, .35f, -.3f, -2);
        var links = Enumerable.Range(3, 500).Select(i => new Link(i, i + 1)).ToList();
        links.AddRange([new(0, 1), new(2, 65538), new(65539, 65540)]);
        var scene = new Scene(points, links.ToArray(), [0, 1]);
        var births = Enumerable.Repeat(.2f, points.Length).ToArray();
        var stats = new RenderStats();
        using var direct = new StillRenderer(scene, style, birthTimes: births, fadeSeconds: .5f, culling: Culling.Off);
        using var compact = new StillRenderer(scene, style, birthTimes: births, fadeSeconds: .5f, stats: stats, culling: Culling.On);
        foreach (float time in new[] { 0f, .45f, 1f })
        foreach (bool route in new[] { false, true })
        {
            var options = new StillOptions(320, 180, 1, ShowRoute: route, Time: time,
                View: new FrameView(new(0, 0, 5), Vector3.Zero, 0, 45));
            var expected = direct.Draw(options).Bytes;
            var actual = compact.Draw(options).Bytes;
            Assert.That(actual.AsSpan().SequenceEqual(expected), Is.True, $"Frame at {time}s, route={route}");
            var frame = stats.Frames[^1];
            Assert.That(frame.Links, Is.LessThan(10));
            if (time == 1 && route) Assert.That(frame.Links, Is.EqualTo(2));
        }
    }

    private static void CheckCrossLinkFade()
    {
        // A visible horizontal cross-link spans the 16-bit index boundary.
        // Other links are offscreen so the culler uses its compact index list.
        const int n = 65537;
        var points = Enumerable.Repeat(new Vector4(-120, 0, 0, 0), n).ToArray();
        points[0] = new(0, -1.5f, 0, 1);
        points[1] = new(-1, 0, 0, -2);
        points[^1] = new(1, 0, 0, -2);
        var links = Enumerable.Range(1, n - 1).Select(i => new Link(i - 1, i)).ToArray();
        links[^1] = new(0, n - 1);
        var scene = new Scene(points, [.. links, new(1, n - 1)], [0]);
        var options = new StillOptions(640, 360, 2, FollowDistance: 5, ShowMarker: false,
            View: new FrameView(new(0, 0, 5), Vector3.Zero, 0, 45));
        byte[] Draw(float opacity, Culling mode)
        {
            var style = GraphStyle.Signal with
                { PreserveBranches = true, CrossLinkOpacity = opacity, DeadEdgeOpacity = 3 };
            using var renderer = new StillRenderer(scene, style, culling: mode);
            return renderer.Draw(options).Bytes;
        }
        var hidden = Draw(0, Culling.Off);
        var faded = Draw(.3f, Culling.Off);
        var full = Draw(1, Culling.Off);
        Assert.That(faded.AsSpan().SequenceEqual(Draw(.3f, Culling.On)), Is.True);
        int red = 4 * ((options.Height / 2) * options.Width + options.Width / 2);
        Assert.That(faded[red], Is.GreaterThan(hidden[red]).And.LessThan(full[red]));
    }

    private static void CheckAlternatives()
    {
        var scene = new Scene(
            [new(-2, -1, 0, 1), new(0, -1, 0, 2), new(2, -1, 0, 3),
             new(-1, 0, 0, -1), new(0, 0, 0, -1), new(1, 0, 0, -1),
             new(-1, 1, 0, -1), new(0, 1, 0, -1), new(1, 1, 0, -1)],
            [new(0, 1), new(1, 2), new(0, 3), new(3, 4), new(4, 5), new(5, 2),
             new(0, 6), new(6, 7), new(7, 8), new(8, 2), new(4, 7)], [0, 1, 2]);
        var style = GraphStyle.Signal with
        {
            PreserveBranches = true, NodeFraction = 0, LinkFraction = 0,
            NodeOpacity = 0, EdgeOpacity = 0, Alternative = Vector3.UnitX, Alternative2 = Vector3.UnitZ
        };
        var options = new StillOptions(640, 360, 1, FollowDistance: 5, ShowMarker: false,
            View: new FrameView(new(0, 0, 5), Vector3.Zero, 0, 45));
        float[] births = [0, 0, 0, 1, 1, 1, 1, 1, 1];
        int[][] paths = [[0, 3, 4, 5, 2], [0, 6, 7, 8, 2]];
        using var plain = new StillRenderer(scene, style, births);
        using var direct = new StillRenderer(scene, style, births, culling: Culling.Off, alternativePaths: paths);
        using var culled = new StillRenderer(scene, style, births, culling: Culling.On, alternativePaths: paths);
        var late = options with { Time = 2 };
        var pixels = direct.Draw(late).Bytes;
        Assert.That(culled.Draw(late).Bytes, Is.EqualTo(pixels));
        int At(int y) => 4 * (y * options.Width + 320);
        Assert.That(pixels[At(180)], Is.GreaterThan(200)); // Red center, absent from context
        Assert.That(pixels[At(93) + 2], Is.GreaterThan(200)); // Blue second branch
        Assert.That(pixels[At(137) + 2], Is.LessThan(30)); // No stroke along the cross-link
        Assert.That(direct.Draw(options).Bytes[At(180)], Is.LessThan(30)); // Before birth
        var hidden = late with { ShowRoute = false };
        Assert.That(direct.Draw(hidden).Bytes, Is.EqualTo(plain.Draw(hidden).Bytes));
        Assert.That(direct.Draw(late).Bytes, Is.EqualTo(pixels));
    }

    private static void CheckLiveSeeks()
    {
        var scene = new Scene(
            [new(-2, -1, 0, 1), new(0, -1, 0, 2), new(2, -1, 0, 3),
             new(-1, 0, 0, -1), new(0, 0, 0, -1), new(1, 0, 0, -1), new(-1, 1, 0, -2)],
            [new(0, 1), new(1, 2), new(0, 3), new(2, 5), new(3, 4), new(4, 5), new(3, 6)], [0, 1, 2]);
        var live = LiveExpansion.Bake(scene, [0, .35, .6], 1, .1f, .15f, 0, 1, 1, 4, default, out var times);
        int[][] paths = [[0, 3, 4, 5, 2]];
        var options = new StillOptions(480, 270, 1, FollowDistance: 5, ShowMarker: false,
            View: new FrameView(new(0, 0, 5), Vector3.Zero, 0, 45), Time: .55f);
        foreach (bool branches in new[] { false, true })
        {
            // Drop the fork interior from context. Node 5 changes draw ID,
            // and its motion must remain aligned with the separate overlay.
            var style = GraphStyle.Signal with { PreserveBranches = branches, NodeFraction = 0 };
            using var direct = new StillRenderer(scene, style, times, .1f, culling: Culling.Off,
                alternativePaths: paths, live: live);
            using var culled = new StillRenderer(scene, style, times, .1f, culling: Culling.On,
                alternativePaths: paths, live: live);
            using var rest = new StillRenderer(scene, style, times, .1f, alternativePaths: paths);
            var mid = direct.Draw(options).Bytes;
            Assert.That(mid.AsSpan().SequenceEqual(rest.Draw(options).Bytes), Is.False);
            var end = options with { Time = 3 };
            Assert.That(direct.Draw(end).Bytes.AsSpan().SequenceEqual(rest.Draw(end).Bytes), Is.True);
            Assert.That(culled.Draw(end).Bytes.AsSpan().SequenceEqual(rest.Draw(end).Bytes), Is.True);
            Assert.That(culled.Draw(options).Bytes.AsSpan().SequenceEqual(mid), Is.True);
            Assert.That(direct.Draw(options).Bytes.AsSpan().SequenceEqual(mid), Is.True);
        }
    }

    private static void CompareDenseFallback()
    {
        foreach (int n in new[] { 1, 257 })
        {
            var points = Enumerable.Range(0, n).Select(i =>
                new Vector4(i % 16 * .1f - .8f, i / 16 * .1f - .8f, 0, i == 0 ? 1 : 0)).ToArray();
            var links = Enumerable.Range(1, n - 1).Select(i => new Link(i - 1, i)).ToArray();
            var scene = new Scene(points, links, [0]);
            var stats = new RenderStats();
            var options = new StillOptions(320, 180, 1, FollowDistance: 5);
            using var direct = new StillRenderer(scene, culling: Culling.Off);
            using var filtered = new StillRenderer(scene, culling: Culling.On, stats: stats);
            var expected = direct.Draw(options).Bytes;
            Assert.That(filtered.Draw(options).Bytes.AsSpan().SequenceEqual(expected), Is.True);
            var frame = stats.Frames.Single();
            Assert.That(frame.KeptNodes, Is.EqualTo(n - 1));
            Assert.That(frame.Nodes, Is.EqualTo(n == 1 ? 0 : n));
            Assert.That(frame.Links, Is.EqualTo(links.Length));
        }
    }
}
