using Graphs3D.Core;
using OpenTK.Mathematics;

namespace Graphs3D.Render.OpenGL;

public readonly record struct Link(int A, int B);

/// <summary>Render data only. XYZ is world space. W encodes a route index plus one, or a nonpositive category.</summary>
public sealed partial record Scene(Vector4[] Points, Link[] Links, int[] Route)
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

    // Both endpoints of each link are stored in ID order, but links are
    // emitted in expansion order. A retained losing leaf may have a lower
    // ID than its surviving parent after other losing states are clipped.
    internal IEnumerable<(int Parent, int Child)> DiscoverBranches()
    {
        var seen = new bool[Points.Length];
        foreach (int i in Route) seen[i] = true;
        foreach (var (a, b) in Links)
        {
            if (seen[a] == seen[b]) continue;
            var (parent, child) = seen[a] ? (a, b) : (b, a);
            seen[child] = true;
            yield return (parent, child);
        }
        if (seen.Contains(false)) throw new InvalidDataException("Expected a route-first scene in discovery order.");
    }

    public (int[] Origin, int[] Layer) RouteBranches()
    {
        var origin = new int[Points.Length];
        var layer = new int[Points.Length];
        for (int i = 0; i < Route.Length; i++) origin[Route[i]] = i;
        foreach (var (a, b) in DiscoverBranches())
        {
            origin[b] = origin[a];
            layer[b] = layer[a] + 1;
        }
        return (origin, layer);
    }

    // Both sampling modes protect all neighbors, including incoming links
    // from positions originally discovered several pushes off the route.
    private int[] ProtectRoute()
    {
        var map = new int[Points.Length];
        Array.Fill(map, -1);
        foreach (int i in Route) map[i] = 0;
        foreach (var (a, b) in Links)
            if (Points[a].W > 0 || Points[b].W > 0) map[a] = map[b] = 0;
        return map;
    }

    internal (Scene Scene, float[]? Births) SampleNodes(float fraction, float[]? births, List<int>? originalIds = null)
    {
        if (fraction == 1) return (this, births);
        var map = ProtectRoute();
        uint threshold = (uint)(fraction * 4294967296d);
        for (int i = 0; i < map.Length; i++)
            if (NodeHash(i) < threshold) map[i] = 0;
        return Compact(map, births, Links, originalIds);
    }

    private (Scene Scene, float[]? Births) Compact(int[] map, float[]? births, IEnumerable<Link> selected,
        List<int>? originalIds)
    {
        int n = 0;
        for (int i = 0; i < map.Length; i++)
            if (map[i] >= 0) map[i] = n++;
        var points = new Vector4[n];
        float[]? remaining = births == null ? null : new float[n];
        for (int i = 0; i < map.Length; i++)
        {
            if (map[i] < 0) continue;
            originalIds?.Add(i);
            points[map[i]] = Points[i];
            if (remaining != null) remaining[map[i]] = births![i];
        }
        var links = selected.Where(l => map[l.A] >= 0 && map[l.B] >= 0)
            .Select(l => new Link(map[l.A], map[l.B])).ToArray();
        return (new Scene(points, links, Route.Select(i => map[i]).ToArray()), remaining);
    }

    internal (int[] Offsets, int[] Indices) Adjacency()
    {
        var offsets = new int[Points.Length + 1];
        foreach (var (a, b) in Links)
        {
            offsets[a + 1]++;
            offsets[b + 1]++;
        }
        for (int i = 1; i < offsets.Length; i++) offsets[i] += offsets[i - 1];
        var cursor = (int[])offsets.Clone();
        var indices = new int[Links.Length * 2];
        foreach (var (a, b) in Links)
        {
            indices[cursor[a]++] = b;
            indices[cursor[b]++] = a;
        }
        return (offsets, indices);
    }

    private static uint NodeHash(int id) => (uint)id * 0x9E3779B9u;

    private static uint LinkHash(int a, int b)
    {
        uint x = NodeHash(a) ^ (uint)b * 0x85EBCA6Bu;
        x = (x ^ (x >> 16)) * 0x7FEB352Du;
        return x ^ (x >> 15);
    }

    // Sample once per take, before upload. Preserve all moves incident to the
    // solution, as well as every node, and leave the physical springs intact.
    internal Scene SampleLinks(float fraction)
    {
        if (fraction == 1) return this;
        uint threshold = (uint)(fraction * 4294967296d);
        bool Keep(Link link)
        {
            if (Points[link.A].W > 0 || Points[link.B].W > 0) return true;
            return LinkHash(link.A, link.B) < threshold;
        }
        return this with { Links = Links.Where(Keep).ToArray() };
    }

    // Group by lower endpoint using edge indices. Mark the first occurrence of
    // each upper endpoint, then emit links in the original stable blend order.
    internal static Link[] UniqueLinks<TMove>(int count, IReadOnlyList<Edge<TMove>> edges)
    {
        var first = new int[count];
        var next = new int[edges.Count];
        for (int i = edges.Count - 1; i >= 0; i--)
        {
            int a = Math.Min(edges[i].From, edges[i].To);
            next[i] = first[a];
            first[a] = i + 1;
        }
        var seen = new int[count];
        int length = 0;
        for (int a = 0; a < count; a++)
        {
            for (int i = first[a] - 1; i >= 0;)
            {
                int b = Math.Max(edges[i].From, edges[i].To);
                int following = next[i] - 1;
                if (b == a || seen[b] == a + 1) next[i] = -1;
                else { seen[b] = a + 1; length++; }
                i = following;
            }
        }
        var links = new Link[length];
        int j = 0;
        for (int i = 0; i < next.Length; i++)
            if (next[i] >= 0)
            {
                var (a, b, _) = edges[i];
                links[j++] = a < b ? new Link(a, b) : new Link(b, a);
            }
        return links;
    }

    internal static Scene Prepare<TState, TMove>(GameGraph<TState, TMove> graph, int seed)
    {
        var links = UniqueLinks(graph.Nodes.Count, graph.Edges);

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
        return new(points, links, route);
    }
}
