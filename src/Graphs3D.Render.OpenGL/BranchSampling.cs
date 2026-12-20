namespace Graphs3D.Render.OpenGL;

public sealed partial record Scene
{
    // The independent sampler's selected IDs give each route position its own
    // budget. Spend it on a depth-first prefix instead of scattered descendants.
    private int[] SelectBranches(float fraction, int[] parent)
    {
        var map = ProtectRoute();
        var first = new int[Points.Length];
        var next = new int[Points.Length];
        var origin = new int[Points.Length];
        var budget = new int[Route.Length];
        Array.Fill(first, -1);
        for (int i = 0; i < Route.Length; i++) origin[Route[i]] = i;

        uint threshold = (uint)(fraction * 4294967296d);
        foreach (var (a, b) in DiscoverBranches())
        {
            parent[b] = a;
            origin[b] = origin[a];
            next[b] = first[a];
            first[a] = b;
            if (map[b] < 0 && NodeHash(b) < threshold) budget[origin[b]]++;
        }

        // Push siblings in reverse discovery order. A subtree is completed
        // before the next sibling starts. Only the last one may be partial.
        var stack = new Stack<int>();
        for (int i = 0; i < Route.Length; i++)
        {
            int remaining = budget[i];
            stack.Clear();
            stack.Push(Route[i]);
            while (remaining > 0 && stack.TryPop(out int id))
            {
                if (map[id] < 0)
                {
                    map[id] = 0;
                    remaining--;
                }
                for (int child = first[id]; child >= 0; child = next[child])
                    stack.Push(child);
            }
        }
        return map;
    }

    // Work on the unsampled scene once, before upload. Keep the point and
    // birth arrays in place when only thinning or fading cross-links.
    internal (Scene Scene, float[]? Births) SampleBranches(GraphStyle style, float[]? births, List<int>? originalIds = null)
    {
        if (style.NodeFraction == 1 && style.LinkFraction == 1 && style.CrossLinkOpacity == 1)
            return (this, births);

        var parent = new int[Points.Length];
        int[]? map = null;
        if (style.NodeFraction < 1)
            map = SelectBranches(style.NodeFraction, parent);
        else
            foreach (var (a, b) in DiscoverBranches()) parent[b] = a;

        // Only non-tree links are optional. Preserve original blend order and
        // hash the original IDs even when the draw IDs will be compacted.
        IEnumerable<Link> SelectedLinks()
        {
            long links = (long)(style.LinkFraction * 4294967296d);
            foreach (var (a, b) in Links)
            {
                if (map != null && (map[a] < 0 || map[b] < 0)) continue;
                if (Points[a].W > 0 || Points[b].W > 0 || parent[a] == b || parent[b] == a)
                    yield return new Link(a, b);
                else if (style.CrossLinkOpacity > 0 && LinkHash(a, b) < links)
                {
                    // Scene links are undirected and sorted. Reverse just these
                    // draw endpoints to carry the fade flag without a GPU buffer.
                    yield return style.CrossLinkOpacity < 1 ? new Link(b, a) : new Link(a, b);
                }
            }
        }

        return map == null
            ? (this with { Links = SelectedLinks().ToArray() }, births)
            : Compact(map, births, SelectedLinks(), originalIds);
    }
}
