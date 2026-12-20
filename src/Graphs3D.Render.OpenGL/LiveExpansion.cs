using System.Runtime.InteropServices;
using OpenTK.Mathematics;

namespace Graphs3D.Render.OpenGL;

/// <summary>Per-node motion checkpoints in scene order. The take stores discovery times separately.</summary>
public sealed record LiveExpansion(float SettleSeconds, byte[] Checkpoints)
{
    internal const int Knots = 9;
    private const int Steps = (Knots - 1) * 2;
    private const int Stride = Knots * 3 * sizeof(float);

    internal ReadOnlySpan<Vector3> Track(int id) =>
        MemoryMarshal.Cast<byte, Vector3>(Checkpoints.AsSpan(id * Stride, Stride));

    internal Storage Upload(IReadOnlyList<int>? originalIds)
    {
        if (originalIds == null) return Storage.Upload(Checkpoints);
        var selected = new byte[originalIds.Count * Stride];
        for (int i = 0; i < originalIds.Count; i++)
            Buffer.BlockCopy(Checkpoints, originalIds[i] * Stride, selected, i * Stride, Stride);
        return Storage.Upload(selected);
    }

    public static LiveExpansion Bake(Scene scene, double[] pushStarts, int lead, float fade, float layerSeconds,
        int nodesPerSecond, float settleSeconds, float edgeLength, double duration, CancellationToken token,
        out float[] births)
    {
        token.ThrowIfCancellationRequested();
        int n = scene.Points.Length;
        var parent = new int[n];
        births = Schedule(scene, pushStarts, lead, fade, layerSeconds, nodesPerSecond, parent, token);
        var data = new byte[checked(n * Stride)];
        var tracks = MemoryMarshal.Cast<byte, Vector3>(data.AsSpan());
        var (offsets, adjacent) = scene.Adjacency();
        var positions = new Vector3[n];
        var velocity = new Vector3[n];
        var placed = new bool[n];
        var grid = new Neighborhood();
        // Only moving nodes have integration events. Frozen nodes remain in
        // the grid, so new neighbors feel them without moving the old graph.
        var events = new PriorityQueue<(int Id, int Step), (double Time, int Id)>();
        for (int i = 0; i < n; i++)
        {
            if (births[i] < duration) events.Enqueue((i, 0), (births[i], i));
            else tracks.Slice(i * Knots, Knots).Fill(scene.Points[i].Xyz);
        }

        int processed = 0;
        while (events.TryDequeue(out var e, out _))
        {
            if ((processed++ & 1023) == 0) token.ThrowIfCancellationRequested();
            var (id, step) = e;
            var target = scene.Points[id].Xyz;
            var track = tracks.Slice(id * Knots, Knots);
            Vector3 rest = target / edgeLength;
            if (step == 0)
            {
                placed[id] = true;
                if (scene.Points[id].W > 0)
                {
                    positions[id] = rest;
                    track.Fill(target);
                    grid.Add(id, rest);
                    continue;
                }
                // Follow the spring direction, starting beside the moving parent.
                int source = parent[id];
                Vector3 d = target - scene.Points[source].Xyz;
                positions[id] = positions[source] + d * (.14f / Math.Max(.00001f, d.Length));
                grid.Add(id, positions[id]);
            }
            else
            {
                Vector3 p = positions[id], spring = default;
                int degree = 0;
                for (int i = offsets[id]; i < offsets[id + 1]; i++)
                {
                    int other = adjacent[i];
                    if (!placed[other]) continue;
                    Vector3 delta = positions[other] - p;
                    spring += delta * (1 - .9f / Math.Max(.001f, delta.Length));
                    degree++;
                }
                var force = spring * (.05f / Math.Max(1, degree)) + grid.Repel(p, positions) * .075f;
                // Increase the attraction to the cached layout as the spring cools.
                float age = (float)step / Steps;
                var v = velocity[id] * (.72f - .4f * age) + force + (rest - p) * (.075f + .18f * age);
                velocity[id] = v * Math.Min(1, .34f / Math.Max(.0001f, v.Length));
                float lockIn = Math.Max(0, 2 * age - 1);
                var next = Vector3.Lerp(p + velocity[id], rest, lockIn * lockIn);
                grid.Move(id, p, next);
                positions[id] = next;
            }
            if (step % 2 == 0) track[step / 2] = step == Steps ? target : positions[id] * edgeLength;
            if (step < Steps)
                events.Enqueue((id, step + 1), (births[id] + (step + 1) * (double)settleSeconds / Steps, id));
        }
        return new(settleSeconds, data);
    }

    // Use the same first-discovery tree as connected sampling. A later
    // cross-link must never cause a bud to appear before its parent.
    private static float[] Schedule(Scene scene, double[] starts, int lead, float fade, float delay, int rate,
        int[] parent, CancellationToken token)
    {
        int n = scene.Points.Length;
        var births = new float[n];
        var first = new int[n];
        var next = new int[n];
        Array.Fill(first, -1);
        foreach (var (a, b) in scene.DiscoverBranches())
        {
            parent[b] = a;
            next[b] = first[a];
            first[a] = b;
        }
        var pending = new PriorityQueue<int, (double Time, int Id)>();
        void Expand(int id, double time)
        {
            births[id] = (float)time;
            double ready = Math.Max(0, time) + delay;
            for (int child = first[id]; child >= 0; child = next[child])
                pending.Enqueue(child, (ready, child));
        }

        // Reserve the solution independently of the side-node budget. Spread
        // initial lookahead over the pre-roll instead of one large first frame.
        Expand(scene.Route[0], -fade);
        lead = Math.Min(lead, scene.Route.Length - 1);
        for (int i = 1; i < scene.Route.Length; i++)
        {
            double deadline = i > lead ? starts[i - lead] : starts[1] * i / (lead + 1);
            Expand(scene.Route[i], deadline - fade);
        }

        double available = 0;
        while (pending.TryDequeue(out int id, out var key))
        {
            token.ThrowIfCancellationRequested();
            double time = Math.Max(available, key.Time);
            Expand(id, time);
            if (rate > 0) available = time + 1d / rate;
        }
        return births;
    }

    // Cell width equals the repulsion cutoff, in units of layout edge length.
    private sealed class Neighborhood
    {
        private const float Width = 1.4f;
        private readonly Dictionary<Vector3i, List<int>> cells = [];

        private static Vector3i Cell(Vector3 p) => new((int)MathF.Floor(p.X / Width),
            (int)MathF.Floor(p.Y / Width), (int)MathF.Floor(p.Z / Width));

        public void Add(int id, Vector3 p)
        {
            var key = Cell(p);
            if (!cells.TryGetValue(key, out var ids)) cells[key] = ids = [];
            ids.Add(id);
        }

        public void Move(int id, Vector3 p, Vector3 next)
        {
            var key = Cell(p);
            if (key == Cell(next)) return;
            var ids = cells[key];
            ids.Remove(id);
            if (ids.Count == 0) cells.Remove(key);
            Add(id, next);
        }

        public Vector3 Repel(Vector3 p, Vector3[] positions)
        {
            Vector3 force = default;
            var center = Cell(p);
            for (int z = -1; z <= 1; z++)
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (!cells.TryGetValue(center + new Vector3i(x, y, z), out var ids)) continue;
                foreach (int i in ids)
                {
                    var d = p - positions[i];
                    float r2 = d.LengthSquared;
                    if (r2 >= Width * Width) continue;
                    float r = MathF.Sqrt(r2 + .02f);
                    force += d * ((1 - r / Width) / r);
                }
            }
            return force;
        }
    }
}
