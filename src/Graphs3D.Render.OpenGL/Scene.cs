using Graphs3D.Core;
using OpenTK.Mathematics;

namespace Graphs3D.Render.OpenGL;

public readonly record struct Link(int A, int B);

/// <summary>Render data only. XYZ is world space. W encodes a route index plus one, or a nonpositive category.</summary>
public sealed record Scene(Vector4[] Points, Link[] Links, int[] Route)
{
    public Vector3 Center
    {
        get
        {
            var min = Points[0].Xyz;
            var max = min;
            foreach (var p in Points)
            {
                min = Vector3.ComponentMin(min, p.Xyz);
                max = Vector3.ComponentMax(max, p.Xyz);
            }
            return (min + max) * .5f;
        }
    }

    public Vector3 Marker(int push, float fraction)
    {
        var start = Points[Route[push]].Xyz;
        return fraction == 0 ? start : Vector3.Lerp(start, Points[Route[push + 1]].Xyz, fraction);
    }

    internal static Scene Prepare<TState, TMove>(GameGraph<TState, TMove> graph, int seed)
    {
        var unique = new HashSet<Link>();
        var links = new List<Link>();
        foreach (var (a, b, _) in graph.Edges)
        {
            var link = a < b ? new Link(a, b) : new Link(b, a);
            if (a != b && unique.Add(link)) links.Add(link);
        }

        var points = new Vector4[graph.Nodes.Count];
        for (int i = 0; i < points.Length; i++)
            points[i].W = graph.Nodes[i].Goal switch
            {
                Reachability.Reachable => -1,
                Reachability.Unreachable => -2,
                _ => 0
            };

        var route = graph.Route.ToArray();
        var random = new Random(seed);
        float Noise() => random.NextSingle() * 2 - 1;
        Vector3 Scatter() => new(Noise(), Noise(), Noise());

        // Start near connected positions, independent of all board coordinates. Give
        // long solution paths some room to unfold before the springs take over.
        float span = Math.Min(route.Length * 0.83f, MathF.Cbrt(points.Length) * 2.8f);
        for (int i = 0; i < route.Length; i++)
        {
            float t = (float)i / Math.Max(1, route.Length - 1) - 0.5f;
            var center = new Vector3(t, 0.14f * MathF.Sin(8 * t), 0.12f * MathF.Cos(10 * t)) * span;
            points[route[i]] = new Vector4(center + Scatter() * 0.52f, i + 1);
        }

        // Every non-route node was discovered by an earlier push.
        float spread = Math.Max(1, MathF.Cbrt((float)points.Length / Math.Max(1, route.Length)) * 0.47f);
        var placed = new bool[points.Length];
        placed[0] = true;
        foreach (int i in route) placed[i] = true;
        foreach (var (from, to, _) in graph.Edges)
        {
            if (placed[to]) continue;
            points[to].Xyz = points[from].Xyz + Scatter() * spread;
            placed[to] = true;
        }
        return new(points, links.ToArray(), route);
    }
}
